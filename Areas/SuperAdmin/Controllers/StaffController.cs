using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using BomaFiti.Authorization;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;

namespace BomaFiti.Areas.SuperAdmin.Controllers
{
    /// <summary>
    /// Platform admins: Trustline staff who work under the SuperAdmin.
    ///
    /// SuperAdmin only, and not delegable - a platform admin who could create
    /// or re-permission other platform admins could promote themselves.
    ///
    /// Staff are deactivated, never deleted. Every support visit in
    /// ImpersonationLog points at the person who made it, and deleting them
    /// would break that trail.
    /// </summary>
    [Area("SuperAdmin")]
    [Authorize(Roles = AppRoles.SuperAdmin)]
    public class StaffController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly BomaPlatformDbContext _db;
        private readonly IPermissionMatrixService _matrix;
        private readonly IEmailSender _emailSender;
        private readonly IConfiguration _configuration;

        public StaffController(
            UserManager<ApplicationUser> userManager,
            BomaPlatformDbContext db,
            IPermissionMatrixService matrix,
            IEmailSender emailSender,
            IConfiguration configuration)
        {
            _userManager = userManager;
            _db = db;
            _matrix = matrix;
            _emailSender = emailSender;
            _configuration = configuration;
        }

        private string LoginUrl =>
            $"{_configuration["AppBaseUrl"]?.TrimEnd('/')}/account/login";

        /// <summary>
        /// What can be granted to staff: the console plus every tenant module,
        /// minus the areas staff may never use (they move money).
        /// </summary>
        private static IReadOnlyList<PermissionModule> StaffModules() =>
            PermissionCatalogue.TenantModules
                .Prepend(PermissionCatalogue.Console)
                .Select(m => new PermissionModule(
                    m.Key, m.Label,
                    m.Areas.Where(a => !PermissionCatalogue.PlatformRestricted
                                           .Contains($"{m.Key}:{a.Key}")).ToList()))
                .Where(m => m.Areas.Count > 0)
                .ToList();

        // The default for a new platform admin: Read wherever an area offers
        // it, Write nowhere. The SuperAdmin ticks Write deliberately.
        private static HashSet<string> DefaultGrants(IEnumerable<PermissionModule> modules)
        {
            var set = new HashSet<string>();
            foreach (var m in modules)
            {
                foreach (var a in m.Areas)
                {
                    if ((a.Offers & AccessLevels.Read) != 0) set.Add($"{m.Key}:{a.Key}:read");
                }
            }
            return set;
        }

        private void PrepareMatrix(IEnumerable<string>? posted, bool useDefaults)
        {
            var modules = StaffModules();

            var granted = useDefaults
                ? DefaultGrants(modules)
                : new HashSet<string>(posted ?? Enumerable.Empty<string>());

            // A posted Write implies Read; show it that way when redisplaying.
            foreach (var g in granted.Where(g => g.EndsWith(":write")).ToList())
            {
                granted.Add(g.Substring(0, g.Length - "write".Length) + "read");
            }

            ViewBag.Matrix = new PermissionMatrixViewModel { Modules = modules, Granted = granted };
        }

        private async Task<int> GetBomaPlatformCompanyIdAsync()
        {
            var id = await _db.Companies
                .Where(c => c.Slug == BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug)
                .Select(c => c.Id)
                .FirstOrDefaultAsync();

            return id;
        }

        // This controller edits platform admins and nobody else. Anything
        // that is not one comes back as "not found".
        private async Task<ApplicationUser?> FindStaffAsync(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;

            var user = await _userManager.FindByIdAsync(id);
            if (user == null) return null;

            return await _userManager.IsInRoleAsync(user, AppRoles.PlatformAdmin) ? user : null;
        }

        public async Task<IActionResult> Index()
        {
            var admins = (await _userManager.GetUsersInRoleAsync(AppRoles.PlatformAdmin))
                .OrderBy(u => u.FullName)
                .ToList();

            var ids = admins.Select(a => a.Id).ToList();

            var perms = await _db.UserPermissions.AsNoTracking()
                .Where(p => ids.Contains(p.UserId))
                .ToListAsync();

            var summary = new Dictionary<string, string>();
            foreach (var a in admins)
            {
                var rows = perms
                    .Where(p => p.UserId == a.Id
                             && !PermissionCatalogue.PlatformRestricted.Contains($"{p.ModuleKey}:{p.AreaKey}"))
                    .ToList();

                var write = rows.Count(r => r.CanWrite);
                var readOnly = rows.Count(r => r.CanRead && !r.CanWrite);
                summary[a.Id] = $"{write} with write, {readOnly} read-only";
            }

            ViewBag.Summary = summary;
            ViewBag.LockedOutIds = admins
                .Where(u => u.LockoutEnd != null && u.LockoutEnd > DateTimeOffset.UtcNow)
                .Select(u => u.Id)
                .ToHashSet();

            return View(admins);
        }

        [HttpGet]
        public IActionResult Create()
        {
            PrepareMatrix(null, useDefaults: true);
            return View(new StaffCreateViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(StaffCreateViewModel model)
        {
            PrepareMatrix(model.Grants, useDefaults: false);

            if (!ModelState.IsValid) return View(model);

            if (await _userManager.FindByEmailAsync(model.Email) != null)
            {
                ModelState.AddModelError(nameof(model.Email), "A user with that email already exists.");
                return View(model);
            }

            var trustlineId = await GetBomaPlatformCompanyIdAsync();
            if (trustlineId == 0)
            {
                ModelState.AddModelError(string.Empty, "Boma Fiti's own company record was not found.");
                return View(model);
            }

            var creator = await _userManager.GetUserAsync(User);
            var tempPassword = GenerateTempPassword();

            using var transaction = await _db.Database.BeginTransactionAsync();

            var user = new ApplicationUser
            {
                UserName = model.Email,
                Email = model.Email,
                FullName = model.FullName,
                PhoneNumber = model.PhoneNumber,
                // Staff belong to Boma Fiti's own company, like the SuperAdmin.
                CompanyId = trustlineId,
                EmailConfirmed = true
            };

            var result = await _userManager.CreateAsync(user, tempPassword);
            if (!result.Succeeded)
            {
                await transaction.RollbackAsync();

                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }
                return View(model);
            }

            await _userManager.AddToRoleAsync(user, AppRoles.PlatformAdmin);

            // No legacy module rows: for staff the area grants ARE the access.
            await _matrix.SaveAsync(user.Id, StaffModules(), model.Grants, creator?.Id,
                syncLegacyModuleAccess: false);

            await transaction.CommitAsync();

            // Emailed only after the commit, so credentials are never sent for
            // an account that then rolls back.
            var company = await _db.Companies.FindAsync(trustlineId);
            var setupToken = await _userManager.GeneratePasswordResetTokenAsync(user);
            var baseUrl = (_configuration["AppBaseUrl"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/');
            var setupUrl = $"{baseUrl}/account/reset-password?userId={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(setupToken)}";
            var template = EmailTemplates.NewAccount(
                model.FullName, company?.Name ?? "Boma Fiti", model.Email, setupUrl);
            var emailed = await _emailSender.SendAsync(
                model.Email, model.FullName, template.Subject, template.Html, template.PlainText);

            TempData["StaffMode"] = "created";
            TempData["StaffName"] = model.FullName;
            TempData["StaffEmail"] = model.Email;
            TempData["StaffEmailed"] = emailed;

            return RedirectToAction(nameof(Credentials));
        }

        public IActionResult Credentials()
        {
            if (TempData.Peek("StaffEmail") == null)
            {
                return RedirectToAction(nameof(Index));
            }
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> Access(string id)
        {
            var target = await FindStaffAsync(id);
            if (target == null) return NotFound();

            ViewBag.Matrix = new PermissionMatrixViewModel
            {
                Modules = StaffModules(),
                Granted = await _matrix.GetGrantedAsync(target.Id)
            };

            return View(new StaffAccessViewModel { UserId = target.Id, FullName = target.FullName });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Access(StaffAccessViewModel model)
        {
            var target = await FindStaffAsync(model.UserId);
            if (target == null) return NotFound();

            var changedBy = await _userManager.GetUserAsync(User);

            await _matrix.SaveAsync(target.Id, StaffModules(), model.Grants, changedBy?.Id,
                syncLegacyModuleAccess: false);

            TempData["StatusMessage"] = $"Updated access for {target.FullName}. It applies from their next click.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(string id)
        {
            var target = await FindStaffAsync(id);
            if (target == null) return NotFound();

            var newPassword = GenerateTempPassword();
            var token = await _userManager.GeneratePasswordResetTokenAsync(target);
            var result = await _userManager.ResetPasswordAsync(target, token, newPassword);

            if (!result.Succeeded)
            {
                TempData["StatusMessage"] =
                    $"Couldn't reset password: {string.Join(" ", result.Errors.Select(e => e.Description))}";
                return RedirectToAction(nameof(Index));
            }

            var template = EmailTemplates.PasswordChangedByAdmin(
                target.FullName, target.Email ?? string.Empty, newPassword, LoginUrl);
            var emailed = await _emailSender.SendAsync(
                target.Email ?? string.Empty, target.FullName,
                template.Subject, template.Html, template.PlainText);

            TempData["StaffMode"] = "reset";
            TempData["StaffName"] = target.FullName;
            TempData["StaffEmail"] = target.Email;
            TempData["StaffPassword"] = newPassword;
            TempData["StaffEmailed"] = emailed;

            return RedirectToAction(nameof(Credentials));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Deactivate(string id)
        {
            var target = await FindStaffAsync(id);
            if (target == null) return NotFound();

            await _userManager.SetLockoutEnabledAsync(target, true);
            await _userManager.SetLockoutEndDateAsync(target, DateTimeOffset.MaxValue);

            // Invalidates their existing sign-in at the next security-stamp
            // check (30 minutes by default), so a deactivated person does not
            // stay signed in indefinitely.
            await _userManager.UpdateSecurityStampAsync(target);

            TempData["StatusMessage"] = $"{target.FullName} has been deactivated and can no longer sign in.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Reactivate(string id)
        {
            var target = await FindStaffAsync(id);
            if (target == null) return NotFound();

            await _userManager.SetLockoutEndDateAsync(target, null);

            TempData["StatusMessage"] = $"{target.FullName} has been reactivated.";
            return RedirectToAction(nameof(Index));
        }

        private static string GenerateTempPassword()
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";
            var bytes = new byte[12];
            RandomNumberGenerator.Fill(bytes);

            var sb = new StringBuilder();
            foreach (var b in bytes)
            {
                sb.Append(chars[b % chars.Length]);
            }
            sb.Append("!1");
            return sb.ToString();
        }
    }
}

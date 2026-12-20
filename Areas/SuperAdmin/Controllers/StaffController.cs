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
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.SuperAdmin.Controllers
{
    /// <summary>
    /// Platform admins: Trustline staff who work under the SuperAdmin.
    ///
    /// Platform admins can inspect the staff directory when granted Read;
    /// only staff with Write may create accounts or change access.
    ///
    /// Staff are deactivated, never deleted. Every support visit in
    /// ImpersonationLog points at the person who made it, and deleting them
    /// would break that trail.
    /// </summary>
    [Area("SuperAdmin")]
    [Authorize(Policy = "AreaAccess:account:staff")]
    public class StaffController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly BomaPlatformDbContext _db;
        private readonly IPermissionMatrixService _matrix;
        private readonly IPermissionService _permissions;
        private readonly IEmailSender _emailSender;
        private readonly IConfiguration _configuration;

        public StaffController(
            UserManager<ApplicationUser> userManager,
            BomaPlatformDbContext db,
            IPermissionMatrixService matrix,
            IPermissionService permissions,
            IEmailSender emailSender,
            IConfiguration configuration)
        {
            _userManager = userManager;
            _db = db;
            _matrix = matrix;
            _permissions = permissions;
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
                .Append(PermissionCatalogue.Account)
                .Select(m => new PermissionModule(
                    m.Key, m.Label,
                    m.Areas.Where(a => !PermissionCatalogue.PlatformRestricted
                                           .Contains($"{m.Key}:{a.Key}")).ToList()))
                .Where(m => m.Areas.Count > 0)
                .ToList();

        // New platform admins can view companies and billing, and use
        // platform communications. Everything else starts with no access.
        private static HashSet<string> DefaultGrants(IEnumerable<PermissionModule> modules)
        {
            var set = new HashSet<string>();
            foreach (var m in modules)
            {
                foreach (var a in m.Areas)
                {
                    if (m.Key == PermissionCatalogue.ConsoleKey && a.Key is "overview" or "companies" or "billing")
                        set.Add($"{m.Key}:{a.Key}:read");
                    if (m.Key == PermissionCatalogue.ConsoleKey && a.Key == "communications")
                        set.Add($"{m.Key}:{a.Key}:write");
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

        private async Task<bool> GrantsWithinCallerAccessAsync(IEnumerable<string>? posted)
        {
            if (User.IsInRole(AppRoles.SuperAdmin)) return true;

            var requested = new HashSet<string>(posted ?? Enumerable.Empty<string>());
            foreach (var module in StaffModules())
            {
                foreach (var area in module.Areas)
                {
                    var prefix = $"{module.Key}:{area.Key}:";
                    if (requested.Contains(prefix + "read")
                        && !await _permissions.HasAccessAsync(User, module.Key, area.Key, AccessLevels.Read))
                        return false;
                    if (requested.Contains(prefix + "write")
                        && !await _permissions.HasAccessAsync(User, module.Key, area.Key, AccessLevels.Write))
                        return false;
                }
            }
            return true;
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
            ViewBag.CanWriteStaff = await _permissions.HasAccessAsync(
                User, PermissionCatalogue.AccountKey, "staff", AccessLevels.Write);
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
        [Authorize(Policy = "AreaAccess:account:staff:write")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(StaffCreateViewModel model)
        {
            PrepareMatrix(model.Grants, useDefaults: false);

            if (!ModelState.IsValid) return View(model);

            var normalizedPhone = PhoneNumberNormalizer.Normalize(model.PhoneNumber);
            if (!normalizedPhone.IsValid)
            {
                ModelState.AddModelError(nameof(model.PhoneNumber), normalizedPhone.Error ?? "Enter a valid Kenyan mobile number.");
                return View(model);
            }

            if (!await GrantsWithinCallerAccessAsync(model.Grants))
            {
                ModelState.AddModelError(string.Empty, "You can only grant access that you already have.");
                return View(model);
            }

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
                PhoneNumber = normalizedPhone.Normalized,
                JobTitle = string.IsNullOrWhiteSpace(model.JobTitle) ? null : model.JobTitle.Trim(),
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

        [HttpGet]
        [Authorize(Policy = "AreaAccess:account:staff:write")]
        public async Task<IActionResult> Edit(string id)
        {
            var target = await FindStaffAsync(id);
            if (target == null) return NotFound();

            return View(new PlatformStaffEditViewModel
            {
                UserId = target.Id,
                FullName = target.FullName,
                Email = target.Email ?? string.Empty,
                PhoneNumber = target.PhoneNumber,
                JobTitle = target.JobTitle
            });
        }

        [HttpPost]
        [Authorize(Policy = "AreaAccess:account:staff:write")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(PlatformStaffEditViewModel model)
        {
            var target = await FindStaffAsync(model.UserId);
            if (target == null) return NotFound();

            var normalizedPhone = PhoneNumberNormalizer.Normalize(model.PhoneNumber);
            if (!normalizedPhone.IsValid)
                ModelState.AddModelError(nameof(model.PhoneNumber), normalizedPhone.Error ?? "Enter a valid Kenyan mobile number.");

            if (!string.Equals(target.Email, model.Email, StringComparison.OrdinalIgnoreCase))
            {
                var existing = await _userManager.FindByEmailAsync(model.Email);
                if (existing != null && existing.Id != target.Id)
                    ModelState.AddModelError(nameof(model.Email), "A user with that email already exists.");
            }

            if (!ModelState.IsValid) return View(model);

            target.FullName = model.FullName.Trim();
            target.JobTitle = string.IsNullOrWhiteSpace(model.JobTitle) ? null : model.JobTitle.Trim();
            target.PhoneNumber = normalizedPhone.Normalized;
            if (!string.Equals(target.Email, model.Email, StringComparison.OrdinalIgnoreCase))
            {
                target.Email = model.Email.Trim();
                target.UserName = target.Email;
                target.NormalizedEmail = target.Email.ToUpperInvariant();
                target.NormalizedUserName = target.Email.ToUpperInvariant();
            }

            var update = await _userManager.UpdateAsync(target);
            if (!update.Succeeded)
            {
                foreach (var error in update.Errors) ModelState.AddModelError(string.Empty, error.Description);
                return View(model);
            }

            TempData["StatusMessage"] = $"Updated contact details for {target.FullName}.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Policy = "AreaAccess:account:staff:write")]
        public IActionResult Credentials()
        {
            if (TempData.Peek("StaffEmail") == null)
            {
                return RedirectToAction(nameof(Index));
            }
            return View();
        }

        [HttpGet]
        [Authorize(Policy = "AreaAccess:account:staff:write")]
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
        [Authorize(Policy = "AreaAccess:account:staff:write")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Access(StaffAccessViewModel model)
        {
            var target = await FindStaffAsync(model.UserId);
            if (target == null) return NotFound();

            var currentUser = await _userManager.GetUserAsync(User);
            if (target.Id == currentUser?.Id && !User.IsInRole(AppRoles.SuperAdmin))
                return Forbid();
            if (!await GrantsWithinCallerAccessAsync(model.Grants))
            {
                PrepareMatrix(model.Grants, useDefaults: false);
                ModelState.AddModelError(string.Empty, "You can only grant access that you already have.");
                model.FullName = target.FullName;
                return View(model);
            }

            var changedBy = await _userManager.GetUserAsync(User);

            await _matrix.SaveAsync(target.Id, StaffModules(), model.Grants, changedBy?.Id,
                syncLegacyModuleAccess: false);

            TempData["StatusMessage"] = $"Updated access for {target.FullName}. It applies from their next click.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [Authorize(Policy = "AreaAccess:account:staff:write")]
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
        [Authorize(Policy = "AreaAccess:account:staff:write")]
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
        [Authorize(Policy = "AreaAccess:account:staff:write")]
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

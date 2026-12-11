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

namespace BomaFiti.Areas.Dashboard.Controllers
{
    [Area("Dashboard")]
    [Authorize(Roles = AppRoles.Owner)]
    public class TeamController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly BomaPlatformDbContext _db;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly IEmailSender _emailSender;
        private readonly IConfiguration _configuration;
        private readonly IPermissionMatrixService _matrix;

        public TeamController(
            UserManager<ApplicationUser> userManager,
            BomaPlatformDbContext db,
            ICurrentCompanyContext companyContext,
            IEmailSender emailSender,
            IConfiguration configuration,
            IPermissionMatrixService matrix)
        {
            _userManager = userManager;
            _db = db;
            _companyContext = companyContext;
            _emailSender = emailSender;
            _configuration = configuration;
            _matrix = matrix;
        }

        private string PasswordSetupUrl(ApplicationUser user, string token)
        {
            var baseUrl = (_configuration["AppBaseUrl"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/');
            return $"{baseUrl}/account/reset-password?userId={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(token)}";
        }

        private string LoginUrl =>
            $"{_configuration["AppBaseUrl"]?.TrimEnd('/')}/account/login";

        /// <summary>
        /// Platform staff are managed from the SuperAdmin console only. The
        /// team page neither lists them nor acts on them, so a company admin
        /// of Boma Fiti's own company cannot edit, lock out or remove the
        /// people who run the platform.
        /// </summary>
        private async Task<bool> IsPlatformUserAsync(ApplicationUser user)
        {
            var roles = await _userManager.GetRolesAsync(user);
            return roles.Contains(AppRoles.SuperAdmin) || roles.Contains(AppRoles.PlatformAdmin);
        }

        private async Task PrepareMatrixAsync(int companyId, IEnumerable<string>? posted)
        {
            var granted = new HashSet<string>(posted ?? Enumerable.Empty<string>());

            // A posted Write implies Read; show it that way when redisplaying.
            foreach (var g in granted.Where(g => g.EndsWith(":write")).ToList())
            {
                granted.Add(g.Substring(0, g.Length - "write".Length) + "read");
            }

            ViewBag.Matrix = new PermissionMatrixViewModel
            {
                Modules = await _matrix.GetGrantableModulesAsync(companyId),
                Granted = granted,
                EmptyMessage = "Your company has no modules enabled yet - contact Trustline to add some before assigning team access."
            };
        }

        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var company = await _db.Companies.FindAsync(companyId.Value);
            ViewBag.CompanyName = company?.Name;

            var allMembers = await _db.Users
                .Where(u => u.CompanyId == companyId && u.TenantId == null)
                .OrderBy(u => u.FullName)
                .ToListAsync();

            var roleByUser = new Dictionary<string, string>();
            var teamMembers = new List<ApplicationUser>();

            foreach (var u in allMembers)
            {
                var roles = await _userManager.GetRolesAsync(u);

                if (roles.Contains(AppRoles.SuperAdmin) || roles.Contains(AppRoles.PlatformAdmin))
                {
                    continue; // platform staff are not part of a company's team list
                }

                roleByUser[u.Id] = roles.FirstOrDefault() ?? "-";
                teamMembers.Add(u);
            }

            var memberIds = teamMembers.Select(t => t.Id).ToList();

            var accessByUser = await _db.UserModuleAccess
                .Where(uma => memberIds.Contains(uma.UserId))
                .Include(uma => uma.Module)
                .ToListAsync();

            ViewBag.AccessByUser = accessByUser
                .GroupBy(a => a.UserId)
                .ToDictionary(g => g.Key, g => g.Select(a => a.Module.Name).ToList());

            ViewBag.RoleByUser = roleByUser;

            var lockedOutIds = teamMembers
                .Where(u => u.LockoutEnd != null && u.LockoutEnd > DateTimeOffset.UtcNow)
                .Select(u => u.Id)
                .ToHashSet();
            ViewBag.LockedOutIds = lockedOutIds;
            ViewBag.CurrentUserId = (await _userManager.GetUserAsync(User))?.Id;

            return View(teamMembers);
        }

        [HttpGet]
        public async Task<IActionResult> Add()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await PrepareMatrixAsync(companyId.Value, null);
            return View(new AddTeamMemberViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Add(AddTeamMemberViewModel model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await PrepareMatrixAsync(companyId.Value, model.Grants);

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            if (await _userManager.FindByEmailAsync(model.Email) != null)
            {
                ModelState.AddModelError(nameof(model.Email), "A user with that email already exists.");
                return View(model);
            }

            var grantable = await _matrix.GetGrantableModulesAsync(companyId.Value);
            var creator = await _userManager.GetUserAsync(User);

            using var transaction = await _db.Database.BeginTransactionAsync();

            var tempPassword = GenerateTempPassword();

            var user = new ApplicationUser
            {
                UserName = model.Email,
                Email = model.Email,
                FullName = model.FullName,
                PhoneNumber = model.PhoneNumber,
                CompanyId = companyId.Value,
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

            await _userManager.AddToRoleAsync(user, AppRoles.Staff);

            // Grants are written inside the same transaction as the account,
            // so a person never exists half-configured.
            await _matrix.SaveAsync(user.Id, grantable, model.Grants, creator?.Id, syncLegacyModuleAccess: true);

            await transaction.CommitAsync();

            // Email is sent AFTER the transaction commits - sending inside
            // it would risk emailing credentials for an account that then
            // gets rolled back and never actually exists.
            var company = await _db.Companies.FindAsync(companyId.Value);
            var setupToken = await _userManager.GeneratePasswordResetTokenAsync(user);
            var template = EmailTemplates.NewAccount(
                model.FullName, company?.Name ?? "your organisation", model.Email, PasswordSetupUrl(user, setupToken));
            var emailed = await _emailSender.SendAsync(
                model.Email, model.FullName, template.Subject, template.Html, template.PlainText);

            TempData["NewUserName"] = model.FullName;
            TempData["NewUserEmail"] = model.Email;
            TempData["EmailSent"] = emailed;

            return RedirectToAction(nameof(Added));
        }

        public IActionResult Added()
        {
            if (TempData.Peek("NewUserEmail") == null)
            {
                return RedirectToAction(nameof(Index));
            }
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> Edit(string id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var targetUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == companyId && u.TenantId == null);
            if (targetUser == null || await IsPlatformUserAsync(targetUser)) return NotFound();

            var model = new EditTeamMemberViewModel
            {
                UserId = targetUser.Id,
                FullName = targetUser.FullName,
                Email = targetUser.Email ?? string.Empty,
                PhoneNumber = targetUser.PhoneNumber
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(EditTeamMemberViewModel model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var targetUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == model.UserId && u.CompanyId == companyId && u.TenantId == null);
            if (targetUser == null || await IsPlatformUserAsync(targetUser)) return NotFound();

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            if (!string.Equals(targetUser.Email, model.Email, StringComparison.OrdinalIgnoreCase))
            {
                var existing = await _userManager.FindByEmailAsync(model.Email);
                if (existing != null && existing.Id != targetUser.Id)
                {
                    ModelState.AddModelError(nameof(model.Email), "A user with that email already exists.");
                    return View(model);
                }

                targetUser.Email = model.Email;
                targetUser.UserName = model.Email;
                targetUser.NormalizedEmail = model.Email.ToUpperInvariant();
                targetUser.NormalizedUserName = model.Email.ToUpperInvariant();
            }

            targetUser.FullName = model.FullName;
            targetUser.PhoneNumber = model.PhoneNumber;

            var result = await _userManager.UpdateAsync(targetUser);

            if (!result.Succeeded)
            {
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }
                return View(model);
            }

            TempData["StatusMessage"] = $"Updated details for {targetUser.FullName}.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> ManageAccess(string id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var targetUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == companyId && u.TenantId == null);
            if (targetUser == null || await IsPlatformUserAsync(targetUser)) return NotFound();

            // Admins already have everything their company has, so ticking
            // boxes for them would mean nothing. Say so rather than show a
            // matrix that changes nothing.
            if (await _userManager.IsInRoleAsync(targetUser, AppRoles.Owner))
            {
                TempData["StatusMessage"] =
                    $"{targetUser.FullName} is a company admin and already has access to everything your company has. " +
                    "Permissions apply to regular team members.";
                return RedirectToAction(nameof(Index));
            }

            ViewBag.Matrix = new PermissionMatrixViewModel
            {
                Modules = await _matrix.GetGrantableModulesAsync(companyId.Value),
                Granted = await _matrix.GetGrantedAsync(targetUser.Id),
                EmptyMessage = "Your company has no modules enabled."
            };

            return View(new ManageAccessViewModel
            {
                UserId = targetUser.Id,
                UserFullName = targetUser.FullName
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ManageAccess(ManageAccessViewModel model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var targetUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == model.UserId && u.CompanyId == companyId && u.TenantId == null);
            if (targetUser == null || await IsPlatformUserAsync(targetUser)) return NotFound();

            if (await _userManager.IsInRoleAsync(targetUser, AppRoles.Owner))
            {
                TempData["StatusMessage"] = "Company admins already have full access; nothing was changed.";
                return RedirectToAction(nameof(Index));
            }

            // A company can only hand out what it owns. Anything posted for a
            // module outside this list is ignored by the service.
            var grantable = await _matrix.GetGrantableModulesAsync(companyId.Value);
            var changedBy = await _userManager.GetUserAsync(User);

            await _matrix.SaveAsync(targetUser.Id, grantable, model.Grants, changedBy?.Id, syncLegacyModuleAccess: true);

            TempData["StatusMessage"] = $"Updated access for {targetUser.FullName}.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(string id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var targetUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == companyId && u.TenantId == null);
            if (targetUser == null || await IsPlatformUserAsync(targetUser)) return NotFound();

            var newPassword = GenerateTempPassword();
            var token = await _userManager.GeneratePasswordResetTokenAsync(targetUser);
            var result = await _userManager.ResetPasswordAsync(targetUser, token, newPassword);

            if (!result.Succeeded)
            {
                TempData["StatusMessage"] = $"Couldn't reset password: {string.Join(" ", result.Errors.Select(e => e.Description))}";
                return RedirectToAction(nameof(Index));
            }

            var resetTemplate = EmailTemplates.PasswordChangedByAdmin(
                targetUser.FullName, targetUser.Email ?? string.Empty, newPassword, LoginUrl);
            var resetEmailed = await _emailSender.SendAsync(
                targetUser.Email ?? string.Empty, targetUser.FullName,
                resetTemplate.Subject, resetTemplate.Html, resetTemplate.PlainText);

            TempData["ResetUserName"] = targetUser.FullName;
            TempData["ResetUserEmail"] = targetUser.Email;
            TempData["ResetUserPassword"] = newPassword;
            TempData["EmailSent"] = resetEmailed;

            return RedirectToAction(nameof(PasswordReset));
        }

        public IActionResult PasswordReset()
        {
            if (TempData.Peek("ResetUserEmail") == null)
            {
                return RedirectToAction(nameof(Index));
            }
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Deactivate(string id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var currentUser = await _userManager.GetUserAsync(User);
            if (id == currentUser?.Id)
            {
                TempData["StatusMessage"] = "You can't deactivate your own account.";
                return RedirectToAction(nameof(Index));
            }

            var targetUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == companyId && u.TenantId == null);
            if (targetUser == null || await IsPlatformUserAsync(targetUser)) return NotFound();

            await _userManager.SetLockoutEnabledAsync(targetUser, true);
            await _userManager.SetLockoutEndDateAsync(targetUser, DateTimeOffset.MaxValue);

            TempData["StatusMessage"] = $"{targetUser.FullName} has been deactivated and can no longer sign in.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Reactivate(string id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var targetUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == companyId && u.TenantId == null);
            if (targetUser == null || await IsPlatformUserAsync(targetUser)) return NotFound();

            await _userManager.SetLockoutEndDateAsync(targetUser, null);

            TempData["StatusMessage"] = $"{targetUser.FullName} has been reactivated.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Remove(string id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var currentUser = await _userManager.GetUserAsync(User);
            if (id == currentUser?.Id)
            {
                TempData["StatusMessage"] = "You can't remove your own account.";
                return RedirectToAction(nameof(Index));
            }

            var targetUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == companyId && u.TenantId == null);
            if (targetUser == null || await IsPlatformUserAsync(targetUser)) return NotFound();

            if (await _userManager.IsInRoleAsync(targetUser, AppRoles.Owner))
            {
                var adminUsers = await _userManager.GetUsersInRoleAsync(AppRoles.Owner);
                var adminCountInThisCompany = adminUsers.Count(u => u.CompanyId == companyId);

                if (adminCountInThisCompany <= 1)
                {
                    TempData["StatusMessage"] = "You can't remove the last admin of the company. Promote someone else first.";
                    return RedirectToAction(nameof(Index));
                }
            }

            var name = targetUser.FullName;
            var result = await _userManager.DeleteAsync(targetUser);

            if (!result.Succeeded)
            {
                TempData["StatusMessage"] = $"Couldn't remove {name}: {string.Join(" ", result.Errors.Select(e => e.Description))}";
                return RedirectToAction(nameof(Index));
            }

            // Permission rows reference the user by id with no foreign key, so
            // they are cleared here rather than left orphaned.
            var orphans = await _db.UserPermissions.Where(p => p.UserId == id).ToListAsync();
            _db.UserPermissions.RemoveRange(orphans);
            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = $"{name} has been removed from the company.";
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

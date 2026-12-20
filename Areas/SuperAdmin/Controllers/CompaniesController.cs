using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.SuperAdmin.Controllers
{
    [Area("SuperAdmin")]
    [Authorize(Policy = "AreaAccess:console:companies")]
    public class CompaniesController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly UserManager<ApplicationUser> _userManager;
        public CompaniesController(
            BomaPlatformDbContext db,
            UserManager<ApplicationUser> userManager)
        {
            _db = db;
            _userManager = userManager;
        }

        public async Task<IActionResult> Index(string? q, string? status, string? billingCycle, string? billingMode)
        {
            var companies = await _db.Companies
                .Where(c => c.Slug != BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug)
                .Include(c => c.CompanyModules)
                .ThenInclude(cm => cm.Module)
                .Include(c => c.Subscription)
                .OrderByDescending(c => c.CreatedAtUtc)
                .ToListAsync();
            var owners = await _userManager.GetUsersInRoleAsync(AppRoles.Owner);
            var userCounts = await _db.Users.AsNoTracking()
                .Where(u => u.TenantId == null && u.CompanyId != null)
                .GroupBy(u => u.CompanyId!.Value)
                .Select(g => new { CompanyId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.CompanyId, g => g.Count);
            var rows = companies.Select(c =>
            {
                var owner = owners.FirstOrDefault(u => u.CompanyId == c.Id && u.TenantId == null);
                return new CompanyDirectoryItem
                {
                    Id = c.Id, Name = c.Name, Slug = c.Slug, Address = c.Address,
                    IsActive = c.IsActive, AccountStatus = c.AccountStatus, StatusReason = c.AccountStatusReason,
                    OwnerName = owner?.FullName, OwnerEmail = owner?.Email, OwnerPhone = owner?.PhoneNumber,
                    UserCount = userCounts.GetValueOrDefault(c.Id),
                    BillingCycleMonths = c.Subscription?.BillingCycleMonths,
                    BillingMode = c.Subscription?.BillingMode,
                    SubscriptionActive = c.Subscription?.IsActive == true,
                    HasSubscription = c.Subscription != null
                };
            }).ToList();
            var query = q?.Trim();
            var filtered = rows.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(query))
                filtered = filtered.Where(c => new[] { c.Name, c.Slug, c.Address, c.OwnerName, c.OwnerEmail, c.OwnerPhone }
                    .Any(value => value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true));
            if (status == "active") filtered = filtered.Where(c => c.IsActive && c.AccountStatus == CompanyAccountStatus.Active);
            else if (status == "suspended") filtered = filtered.Where(c => !c.IsActive && c.AccountStatus != CompanyAccountStatus.Unsubscribed);
            else if (status == "unsubscribed") filtered = filtered.Where(c => c.AccountStatus == CompanyAccountStatus.Unsubscribed);
            if (billingCycle == "none") filtered = filtered.Where(c => !c.HasSubscription);
            else if (int.TryParse(billingCycle, out var months)) filtered = filtered.Where(c => c.BillingCycleMonths == months);
            if (billingMode == "inactive") filtered = filtered.Where(c => c.HasSubscription && !c.SubscriptionActive);
            else if (Enum.TryParse<SubscriptionBillingMode>(billingMode, out var mode)) filtered = filtered.Where(c => c.BillingMode == mode);

            return View(new CompanyDirectoryViewModel
            {
                Query = query, StatusFilter = status, BillingCycleFilter = billingCycle,
                BillingModeFilter = billingMode, Companies = filtered.ToList(), SearchIndex = rows
            });
        }

        [HttpGet]
        [Authorize(Policy = "AreaAccess:console:companies:write")]
        public IActionResult Create()
        {
            return View(new OnboardingViewModel());
        }

        [HttpPost]
        [Authorize(Policy = "AreaAccess:console:companies:write")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(OnboardingViewModel model)
        {
            if (model.GenerateTemporaryPassword)
            {
                ModelState.Remove(nameof(model.Password));
                ModelState.Remove(nameof(model.ConfirmPassword));
            }
            else if (string.IsNullOrWhiteSpace(model.Password))
            {
                ModelState.AddModelError(nameof(model.Password), "Enter an initial password or choose to generate one.");
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var normalizedPhone = PhoneNumberNormalizer.Normalize(model.PhoneNumber);
            if (!normalizedPhone.IsValid)
            {
                ModelState.AddModelError(nameof(model.PhoneNumber), normalizedPhone.Error ?? "Enter a valid Kenyan mobile number.");
                return View(model);
            }

            if (await _db.Companies.AnyAsync(c => c.Slug == model.Slug))
            {
                ModelState.AddModelError(nameof(model.Slug), "That slug is already in use.");
                return View(model);
            }

            if (await _userManager.FindByEmailAsync(model.AdminEmail) != null)
            {
                ModelState.AddModelError(nameof(model.AdminEmail), "A user with that email already exists.");
                return View(model);
            }

            var bomaModule = await _db.Modules.SingleOrDefaultAsync(module => module.Key == "boma");
            if (bomaModule == null)
            {
                ModelState.AddModelError(string.Empty, "The Boma Fiti access module is missing. Restart the application to initialize platform data.");
                return View(model);
            }

            using var transaction = await _db.Database.BeginTransactionAsync();

            var company = new Company
            {
                Name = model.CompanyName,
                Slug = model.Slug,
                Address = model.Address.Trim(),
                IsActive = true
            };
            _db.Companies.Add(company);
            await _db.SaveChangesAsync();

            _db.CompanyModules.Add(new CompanyModule { CompanyId = company.Id, ModuleId = bomaModule.Id });
            await _db.SaveChangesAsync();

            var tempPassword = model.GenerateTemporaryPassword ? GenerateTempPassword() : model.Password!;

            var user = new ApplicationUser
            {
                UserName = model.AdminEmail,
                Email = model.AdminEmail,
                FullName = model.AdminFullName,
                PhoneNumber = normalizedPhone.Normalized,
                CompanyId = company.Id,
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

            var roleResult = await _userManager.AddToRoleAsync(user, AppRoles.Owner);
            if (!roleResult.Succeeded)
            {
                await transaction.RollbackAsync();
                foreach (var error in roleResult.Errors)
                    ModelState.AddModelError(string.Empty, error.Description);
                return View(model);
            }

            await transaction.CommitAsync();

            TempData["NewCompanyName"] = company.Name;
            TempData["NewAdminEmail"] = model.AdminEmail;
            TempData["OneTimePassword"] = tempPassword;

            return RedirectToAction(nameof(Onboarded));
        }

        public IActionResult Onboarded()
        {
            if (TempData.Peek("NewAdminEmail") == null || TempData.Peek("OneTimePassword") == null)
            {
                return RedirectToAction(nameof(Index));
            }
            return View();
        }

        [HttpGet]
        [Authorize(Policy = "AreaAccess:console:companies:write")]
        public async Task<IActionResult> EditOwner(int companyId)
        {
            var company = await _db.Companies.FirstOrDefaultAsync(c => c.Id == companyId
                && c.Slug != BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug);
            if (company == null) return NotFound();

            var owner = (await _userManager.GetUsersInRoleAsync(AppRoles.Owner))
                .FirstOrDefault(u => u.CompanyId == companyId && u.TenantId == null);
            if (owner == null) return NotFound();

            return View(new EditCompanyOwnerViewModel
            {
                CompanyId = company.Id,
                UserId = owner.Id,
                FullName = owner.FullName,
                Email = owner.Email ?? string.Empty,
                PhoneNumber = owner.PhoneNumber,
                JobTitle = owner.JobTitle
            });
        }

        [HttpPost]
        [Authorize(Policy = "AreaAccess:console:companies:write")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditOwner(EditCompanyOwnerViewModel model)
        {
            var company = await _db.Companies.FirstOrDefaultAsync(c => c.Id == model.CompanyId
                && c.Slug != BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug);
            if (company == null) return NotFound();

            var owner = await _userManager.FindByIdAsync(model.UserId);
            if (owner == null || owner.CompanyId != company.Id || owner.TenantId != null
                || !await _userManager.IsInRoleAsync(owner, AppRoles.Owner)) return NotFound();

            var normalizedPhone = PhoneNumberNormalizer.Normalize(model.PhoneNumber);
            if (!normalizedPhone.IsValid)
                ModelState.AddModelError(nameof(model.PhoneNumber), normalizedPhone.Error ?? "Enter a valid Kenyan mobile number.");

            if (!string.Equals(owner.Email, model.Email, StringComparison.OrdinalIgnoreCase))
            {
                var existing = await _userManager.FindByEmailAsync(model.Email);
                if (existing != null && existing.Id != owner.Id)
                    ModelState.AddModelError(nameof(model.Email), "A user with that email already exists.");
            }
            if (!ModelState.IsValid) return View(model);

            owner.FullName = model.FullName.Trim();
            owner.JobTitle = string.IsNullOrWhiteSpace(model.JobTitle) ? null : model.JobTitle.Trim();
            owner.PhoneNumber = normalizedPhone.Normalized;
            if (!string.Equals(owner.Email, model.Email, StringComparison.OrdinalIgnoreCase))
            {
                owner.Email = model.Email.Trim();
                owner.UserName = owner.Email;
                owner.NormalizedEmail = owner.Email.ToUpperInvariant();
                owner.NormalizedUserName = owner.Email.ToUpperInvariant();
            }

            var result = await _userManager.UpdateAsync(owner);
            if (!result.Succeeded)
            {
                foreach (var error in result.Errors) ModelState.AddModelError(string.Empty, error.Description);
                return View(model);
            }

            TempData["StatusMessage"] = $"Updated owner contact details for {company.Name}.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = AppRoles.SuperAdmin)]
        public async Task<IActionResult> ResetPassword(int companyId)
        {
            var company = await _db.Companies
                .Where(item => item.Id == companyId && item.Slug != BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug)
                .Select(item => new { item.Id, item.Name })
                .SingleOrDefaultAsync();
            if (company == null) return NotFound();

            var owners = await _userManager.GetUsersInRoleAsync(AppRoles.Owner);
            var owner = owners.FirstOrDefault(user => user.CompanyId == companyId && user.TenantId == null);
            if (owner == null)
            {
                TempData["StatusMessage"] = $"No landlord owner login was found for {company.Name}.";
                return RedirectToAction(nameof(Index));
            }

            var temporaryPassword = GenerateTempPassword();
            var token = await _userManager.GeneratePasswordResetTokenAsync(owner);
            var reset = await _userManager.ResetPasswordAsync(owner, token, temporaryPassword);
            if (!reset.Succeeded)
            {
                TempData["StatusMessage"] = "Password reset failed: " + string.Join(" ", reset.Errors.Select(error => error.Description));
                return RedirectToAction(nameof(Index));
            }

            TempData["ResetCompanyName"] = company.Name;
            TempData["ResetAdminEmail"] = owner.Email;
            TempData["OneTimePassword"] = temporaryPassword;
            return RedirectToAction(nameof(PasswordResetComplete));
        }

        [HttpGet]
        [Authorize(Roles = AppRoles.SuperAdmin)]
        public IActionResult PasswordResetComplete()
        {
            if (TempData.Peek("OneTimePassword") == null || TempData.Peek("ResetAdminEmail") == null)
                return RedirectToAction(nameof(Index));
            return View();
        }

        [HttpGet]
        [Authorize(Policy = "AreaAccess:console:companies:write")]
        public async Task<IActionResult> EditModules(int id)
        {
            var company = await _db.Companies.FindAsync(id);
            if (company == null) return NotFound();

            var tickedIds = await _db.CompanyModules
                .Where(cm => cm.CompanyId == id)
                .Select(cm => cm.ModuleId)
                .ToListAsync();

            var model = new EditCompanyModulesViewModel
            {
                CompanyId = company.Id,
                CompanyName = company.Name,
                AllModules = await _db.Modules.OrderBy(m => m.Name).ToListAsync(),
                SelectedModuleIds = tickedIds
            };

            return View(model);
        }

        [HttpPost]
        [Authorize(Policy = "AreaAccess:console:companies:write")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditModules(int id, List<int> SelectedModuleIds)
        {
            var company = await _db.Companies.FindAsync(id);
            if (company == null) return NotFound();

            var selected = (SelectedModuleIds ?? new List<int>()).ToHashSet();

            var currentTicks = await _db.CompanyModules
                .Where(cm => cm.CompanyId == id)
                .ToListAsync();
            var currentIds = currentTicks.Select(cm => cm.ModuleId).ToHashSet();

            var toAdd = selected.Except(currentIds).ToList();
            var toRemove = currentIds.Except(selected).ToList();

            foreach (var moduleId in toAdd)
            {
                _db.CompanyModules.Add(new CompanyModule { CompanyId = id, ModuleId = moduleId });
            }

            var affectedUserCount = 0;

            if (toRemove.Any())
            {
                var rowsToRemove = currentTicks.Where(cm => toRemove.Contains(cm.ModuleId)).ToList();
                _db.CompanyModules.RemoveRange(rowsToRemove);

                var companyUserIds = await _db.Users
                    .Where(u => u.CompanyId == id)
                    .Select(u => u.Id)
                    .ToListAsync();

                var grantsToRemove = await _db.UserModuleAccess
                    .Where(uma => companyUserIds.Contains(uma.UserId) && toRemove.Contains(uma.ModuleId))
                    .ToListAsync();

                affectedUserCount = grantsToRemove.Select(g => g.UserId).Distinct().Count();
                _db.UserModuleAccess.RemoveRange(grantsToRemove);
            }

            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = affectedUserCount > 0
                ? $"Updated modules for {company.Name}. {affectedUserCount} team member(s) also lost individual access to a module that was removed."
                : $"Updated modules for {company.Name}.";

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = AppRoles.SuperAdmin)]
        public async Task<IActionResult> Deactivate(int id, string? reason)
        {
            var company = await _db.Companies.FindAsync(id);
            if (company == null)
            {
                return NotFound();
            }

            company.IsActive = false;
            company.AccountStatus = CompanyAccountStatus.Suspended;
            company.AccountStatusReason = string.IsNullOrWhiteSpace(reason) ? "Suspended by platform administrator." : reason.Trim()[..Math.Min(reason.Trim().Length, 1000)];
            company.AccountStatusChangedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = $"{company.Name} has been deactivated. Its users can no longer sign in.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = AppRoles.SuperAdmin)]
        public async Task<IActionResult> Reactivate(int id)
        {
            var company = await _db.Companies.FindAsync(id);
            if (company == null)
            {
                return NotFound();
            }

            company.IsActive = true;
            company.AccountStatus = CompanyAccountStatus.Active;
            company.AccountStatusReason = null;
            company.AccountStatusChangedAtUtc = DateTime.UtcNow;
            var subscription = await _db.CompanySubscriptions.FirstOrDefaultAsync(item => item.CompanyId == id);
            if (subscription != null)
            {
                subscription.IsActive = true;
                subscription.AutoDisconnectedAtUtc = null;
                subscription.UpdatedAtUtc = DateTime.UtcNow;
            }
            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = $"{company.Name} has been reactivated.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = AppRoles.SuperAdmin)]
        public async Task<IActionResult> Unsubscribe(int id, string? reason)
        {
            var company = await _db.Companies.Include(item => item.Subscription).FirstOrDefaultAsync(item => item.Id == id);
            if (company == null) return NotFound();
            company.IsActive = false;
            company.AccountStatus = CompanyAccountStatus.Unsubscribed;
            company.AccountStatusReason = string.IsNullOrWhiteSpace(reason) ? "Unsubscribed by platform administrator." : reason.Trim()[..Math.Min(reason.Trim().Length, 1000)];
            company.AccountStatusChangedAtUtc = DateTime.UtcNow;
            if (company.Subscription != null)
            {
                company.Subscription.IsActive = false;
                company.Subscription.AutoDisconnectedAtUtc = null;
                company.Subscription.UpdatedAtUtc = DateTime.UtcNow;
            }
            await _db.SaveChangesAsync();
            TempData["StatusMessage"] = $"{company.Name} has been marked unsubscribed and access disabled.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = AppRoles.SuperAdmin)]
        public async Task<IActionResult> BulkUpdate(List<int> companyIds, string action, string? reason)
        {
            var ids = (companyIds ?? new List<int>()).Where(id => id > 0).Distinct().ToList();
            if (ids.Count == 0)
            {
                TempData["StatusMessage"] = "Select at least one company first.";
                return RedirectToAction(nameof(Index));
            }

            var companies = await _db.Companies
                .Include(company => company.Subscription)
                .Where(company => ids.Contains(company.Id)
                    && company.Slug != BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug)
                .ToListAsync();
            if (companies.Count == 0)
            {
                TempData["StatusMessage"] = "No eligible companies were selected.";
                return RedirectToAction(nameof(Index));
            }

            var now = DateTime.UtcNow;
            var cleanReason = string.IsNullOrWhiteSpace(reason)
                ? null
                : reason.Trim()[..Math.Min(reason.Trim().Length, 1000)];
            switch (action?.Trim().ToLowerInvariant())
            {
                case "suspend":
                    foreach (var company in companies)
                    {
                        company.IsActive = false;
                        company.AccountStatus = CompanyAccountStatus.Suspended;
                        company.AccountStatusReason = cleanReason ?? "Suspended by platform administrator.";
                        company.AccountStatusChangedAtUtc = now;
                    }
                    break;
                case "reactivate":
                    foreach (var company in companies)
                    {
                        company.IsActive = true;
                        company.AccountStatus = CompanyAccountStatus.Active;
                        company.AccountStatusReason = null;
                        company.AccountStatusChangedAtUtc = now;
                        if (company.Subscription != null)
                        {
                            company.Subscription.IsActive = true;
                            company.Subscription.AutoDisconnectedAtUtc = null;
                            company.Subscription.UpdatedAtUtc = now;
                        }
                    }
                    break;
                case "unsubscribe":
                    foreach (var company in companies)
                    {
                        company.IsActive = false;
                        company.AccountStatus = CompanyAccountStatus.Unsubscribed;
                        company.AccountStatusReason = cleanReason ?? "Unsubscribed by platform administrator.";
                        company.AccountStatusChangedAtUtc = now;
                        if (company.Subscription != null)
                        {
                            company.Subscription.IsActive = false;
                            company.Subscription.AutoDisconnectedAtUtc = null;
                            company.Subscription.UpdatedAtUtc = now;
                        }
                    }
                    break;
                default:
                    TempData["StatusMessage"] = "Choose suspend, reactivate or unsubscribe.";
                    return RedirectToAction(nameof(Index));
            }

            await _db.SaveChangesAsync();
            var actionName = action.ToLowerInvariant() switch
            {
                "suspend" => "suspended",
                "reactivate" => "reactivated",
                _ => "unsubscribed"
            };
            TempData["StatusMessage"] = $"{companies.Count} company account(s) {actionName}.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = AppRoles.SuperAdmin)]
        public IActionResult Delete(int id)
        {
            TempData["StatusMessage"] = "Deleting companies is currently disabled. Use Deactivate instead.";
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

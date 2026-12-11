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

        public async Task<IActionResult> Index()
        {
            var companies = await _db.Companies
                .Where(c => c.Slug != BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug)
                .Include(c => c.CompanyModules)
                .ThenInclude(cm => cm.Module)
                .OrderByDescending(c => c.CreatedAtUtc)
                .ToListAsync();

            var userCounts = await _db.Users
                .Where(u => u.TenantId == null)
                .GroupBy(u => u.CompanyId)
                .Where(g => g.Key != null)
                .Select(g => new { CompanyId = g.Key!.Value, Count = g.Count() })
                .ToDictionaryAsync(g => g.CompanyId, g => g.Count);

            ViewBag.UserCounts = userCounts;

            return View(companies);
        }

        [HttpGet]
        [Authorize(Policy = "AreaAccess:console:companies:write")]
        public IActionResult Create()
        {
            return View(new OnboardingViewModel());
        }

        [HttpPost]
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
        public async Task<IActionResult> Deactivate(int id)
        {
            var company = await _db.Companies.FindAsync(id);
            if (company == null)
            {
                return NotFound();
            }

            company.IsActive = false;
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
            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = $"{company.Name} has been reactivated.";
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

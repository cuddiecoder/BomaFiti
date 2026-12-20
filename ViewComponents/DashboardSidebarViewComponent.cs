using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BomaFiti.Authorization;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;

namespace BomaFiti.ViewComponents
{
    public class DashboardSidebarViewComponent : ViewComponent
    {
        private static readonly HashSet<string> SupportedModuleKeys = new(System.StringComparer.OrdinalIgnoreCase)
        {
            "boma"
        };

        private readonly UserManager<ApplicationUser> _userManager;
        private readonly BomaPlatformDbContext _db;
        private readonly ICurrentCompanyContext _companyContext;

        public DashboardSidebarViewComponent(UserManager<ApplicationUser> userManager, BomaPlatformDbContext db, ICurrentCompanyContext companyContext)
        {
            _userManager = userManager;
            _db = db;
            _companyContext = companyContext;
        }

        public async Task<IViewComponentResult> InvokeAsync()
        {
            var claimsUser = (System.Security.Claims.ClaimsPrincipal)HttpContext.User;
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();

            // The "module:area" pairs this person holds, read by the view to
            // hide rows. Null means no filtering. It is set below only for
            // people whose access is limited to specific areas.
            ViewData["VisibleAreas"] = null;

            if (companyId == null)
            {
                return View(new List<AppModule>());
            }

            var companyModules = await _db.CompanyModules
                .Where(cm => cm.CompanyId == companyId)
                .Select(cm => cm.Module)
                .Where(module => SupportedModuleKeys.Contains(module.Key))
                .ToListAsync();

            var isSuperAdmin = claimsUser.IsInRole(AppRoles.SuperAdmin);
            var isPlatformAdmin = claimsUser.IsInRole(AppRoles.PlatformAdmin) && !isSuperAdmin;

            // A platform admin sees only what the SuperAdmin granted them, and
            // never the areas staff may not use (those that move money), even
            // if a grant row for one exists.
            if (isPlatformAdmin)
            {
                var staff = await _userManager.GetUserAsync(claimsUser);
                if (staff == null) return View(new List<AppModule>());

                var held = await LoadHeldAreasAsync(staff.Id);
                held.RemoveWhere(k => PermissionCatalogue.PlatformRestricted.Contains(k));

                ViewData["VisibleAreas"] = held;

                var heldModules = held.Select(k => k.Split(':')[0]).ToHashSet();

                return View(companyModules
                    .Where(m => heldModules.Contains(m.Key))
                    .OrderBy(m => m.Name)
                    .ToList());
            }

            var isActingAs = await _companyContext.IsActingAsAsync();

            // SuperAdmin acting as a company, and company admins, see every
            // module their company owns, with every row.
            if (isActingAs || claimsUser.IsInRole(AppRoles.Owner))
            {
                return View(companyModules.OrderBy(m => m.Name).ToList());
            }

            var user = await _userManager.GetUserAsync(claimsUser);
            if (user == null) return View(new List<AppModule>());

            var grantedModuleIds = await _db.UserModuleAccess
                .Where(uma => uma.UserId == user.Id)
                .Select(uma => uma.ModuleId)
                .ToListAsync();

            var visibleModules = companyModules
                .Where(m => grantedModuleIds.Contains(m.Id))
                .OrderBy(m => m.Name)
                .ToList();

            ViewData["VisibleAreas"] = await LoadHeldAreasAsync(user.Id);

            return View(visibleModules);
        }

        // Read or Write counts as "held". Write always carries Read with it,
        // so this matches what the controllers allow.
        private async Task<HashSet<string>> LoadHeldAreasAsync(string userId)
        {
            var rows = await _db.UserPermissions.AsNoTracking()
                .Where(p => p.UserId == userId && (p.CanRead || p.CanWrite))
                .Select(p => new { p.ModuleKey, p.AreaKey })
                .ToListAsync();

            return rows.Select(r => r.ModuleKey + ":" + r.AreaKey).ToHashSet();
        }
    }
}

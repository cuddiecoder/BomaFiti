using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;

namespace BomaFiti.Authorization
{
    public class ModuleAccessHandler : AuthorizationHandler<ModuleAccessRequirement>
    {
        private readonly BomaPlatformDbContext _db;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ICurrentCompanyContext _companyContext;

        public ModuleAccessHandler(
            BomaPlatformDbContext db,
            UserManager<ApplicationUser> userManager,
            ICurrentCompanyContext companyContext)
        {
            _db = db;
            _userManager = userManager;
            _companyContext = companyContext;
        }

        protected override async Task HandleRequirementAsync(
            AuthorizationHandlerContext context,
            ModuleAccessRequirement requirement)
        {
            if (context.User.Identity?.IsAuthenticated != true)
            {
                return; // not signed in - fail
            }

            // This is a standalone property-management app. Only its core
            // property module is enabled through module-level authorization;
            // legacy Communications/ERP/IDS/Academy module rows are ignored.
            if (!string.Equals(requirement.ModuleKey, "boma", System.StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            // SuperAdmins aren't scoped to a company or a module ticket.
            if (context.User.IsInRole(AppRoles.SuperAdmin))
            {
                context.Succeed(requirement);
                return;
            }

            var user = await _userManager.GetUserAsync(context.User);
            if (user == null)
            {
                return;
            }

            var isPlatformAdmin = context.User.IsInRole(AppRoles.PlatformAdmin);

            // A platform admin is checked against the company they are
            // supporting, not Boma Fiti's own. Everyone else: their own.
            var companyId = isPlatformAdmin
                ? await _companyContext.GetEffectiveCompanyIdAsync()
                : user.CompanyId;

            if (companyId == null)
            {
                return; // no company - fail
            }

            var module = await _db.Modules.FirstOrDefaultAsync(m => m.Key == requirement.ModuleKey);
            if (module == null)
            {
                return; // module key doesn't exist - fail closed, not open
            }

            var companyHasModule = await _db.CompanyModules
                .AnyAsync(cm => cm.CompanyId == companyId && cm.ModuleId == module.Id);

            if (!companyHasModule)
            {
                return; // the COMPANY itself never ticked this module - fail
            }

            // Owner: the company's enabled module is enough.
            if (context.User.IsInRole(AppRoles.Owner))
            {
                context.Succeed(requirement);
                return;
            }

            // Platform admin: holds the module if granted any area in it.
            if (isPlatformAdmin)
            {
                var hasAnyArea = await _db.UserPermissions.AnyAsync(p =>
                    p.UserId == user.Id
                    && p.ModuleKey == requirement.ModuleKey
                    && (p.CanRead || p.CanWrite));

                if (hasAnyArea)
                {
                    context.Succeed(requirement);
                }
                return;
            }

            // Staff: explicit per-user grant on top of the company module.
            var userHasGrant = await _db.UserModuleAccess
                .AnyAsync(uma => uma.UserId == user.Id && uma.ModuleId == module.Id);

            if (userHasGrant)
            {
                context.Succeed(requirement);
            }
        }
    }
}

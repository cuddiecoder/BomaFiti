using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;

namespace BomaFiti.Authorization
{
    public interface IPermissionService
    {
        Task<bool> HasAccessAsync(
            ClaimsPrincipal principal, string moduleKey, string areaKey,
            AccessLevels level, CancellationToken cancellationToken = default);

        /// <summary>
        /// Gives a platform admin the default grants: Read on every area that
        /// offers it, Write on none. Only fills in rows that do not exist, so
        /// a deliberate removal by the SuperAdmin is never undone.
        /// </summary>
        Task EnsurePlatformAdminDefaultsAsync(string userId, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// The single place that answers "may this user do this here".
    ///
    /// Grants are read from the database on every request, never from the
    /// login cookie, so unticking a box takes effect immediately instead of
    /// at the person's next sign-in.
    ///
    /// Fails closed everywhere: an unknown area, a missing company, a missing
    /// module or a missing grant row all mean no.
    /// </summary>
    public class PermissionService : IPermissionService
    {
        private readonly BomaPlatformDbContext _db;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ICurrentCompanyContext _companyContext;

        public PermissionService(
            BomaPlatformDbContext db,
            UserManager<ApplicationUser> userManager,
            ICurrentCompanyContext companyContext)
        {
            _db = db;
            _userManager = userManager;
            _companyContext = companyContext;
        }

        public async Task<bool> HasAccessAsync(
            ClaimsPrincipal principal, string moduleKey, string areaKey,
            AccessLevels level, CancellationToken cancellationToken = default)
        {
            if (principal.Identity?.IsAuthenticated != true) return false;

            var area = PermissionCatalogue.FindArea(moduleKey, areaKey);
            if (area == null) return false;

            // A read-only area has nothing a user could write, so a POST there
            // (refreshing delivery status, say) is treated as a read. Without
            // this, such an action would be impossible for everyone but admins.
            if ((area.Offers & AccessLevels.Write) == 0) level = AccessLevels.Read;

            if (principal.IsInRole(AppRoles.SuperAdmin)) return true;

            var user = await _userManager.GetUserAsync(principal);
            if (user == null) return false;

            var isPlatformAdmin = principal.IsInRole(AppRoles.PlatformAdmin);


            if (isPlatformAdmin && PermissionCatalogue.PlatformRestricted.Contains(moduleKey + ":" + areaKey))
            {
                return false;
            }

            // Operator-console and account areas belong to platform staff;
            // their access is controlled directly by explicit grants.
            if (moduleKey is PermissionCatalogue.ConsoleKey or PermissionCatalogue.AccountKey)
            {
                return isPlatformAdmin
                    && await HasGrantAsync(user.Id, moduleKey, areaKey, level, cancellationToken);
            }

            // A platform admin acts inside whichever company they are
            // supporting; everyone else is bound to their own.
            var companyId = isPlatformAdmin
                ? await _companyContext.GetEffectiveCompanyIdAsync()
                : user.CompanyId;

            if (companyId == null) return false;

            var module = await _db.Modules.AsNoTracking()
                .FirstOrDefaultAsync(m => m.Key == moduleKey, cancellationToken);
            if (module == null) return false;

            // The company must own the module before any per-user grant counts.
            var companyHasModule = await _db.CompanyModules.AsNoTracking()
                .AnyAsync(cm => cm.CompanyId == companyId && cm.ModuleId == module.Id, cancellationToken);
            if (!companyHasModule) return false;

            // A company admin administers their whole company.
            if (principal.IsInRole(AppRoles.Owner)) return true;

            return await HasGrantAsync(user.Id, moduleKey, areaKey, level, cancellationToken);
        }

        private async Task<bool> HasGrantAsync(
            string userId, string moduleKey, string areaKey,
            AccessLevels level, CancellationToken cancellationToken)
        {
            var grant = await _db.UserPermissions.AsNoTracking()
                .FirstOrDefaultAsync(p => p.UserId == userId
                                       && p.ModuleKey == moduleKey
                                       && p.AreaKey == areaKey, cancellationToken);

            if (grant == null) return false;

            // Write includes Read: nobody can edit what they cannot see.
            return (level & AccessLevels.Write) != 0
                ? grant.CanWrite
                : (grant.CanRead || grant.CanWrite);
        }

        public async Task EnsurePlatformAdminDefaultsAsync(
            string userId, CancellationToken cancellationToken = default)
        {
            var existing = (await _db.UserPermissions
                    .Where(p => p.UserId == userId)
                    .Select(p => p.ModuleKey + "|" + p.AreaKey)
                    .ToListAsync(cancellationToken))
                .ToHashSet();

            var added = false;

            foreach (var module in PermissionCatalogue.TenantModules
                         .Prepend(PermissionCatalogue.Console)
                         .Append(PermissionCatalogue.Account))
            {
                foreach (var area in module.Areas)
                {
                    if (existing.Contains(module.Key + "|" + area.Key)) continue;

                    _db.UserPermissions.Add(new UserPermission
                    {
                        UserId = userId,
                        ModuleKey = module.Key,
                        AreaKey = area.Key,
                        CanRead = module.Key == PermissionCatalogue.ConsoleKey
                                  && area.Key is "overview" or "companies" or "billing",
                        CanWrite = module.Key == PermissionCatalogue.ConsoleKey
                                   && area.Key == "communications"
                    });
                    added = true;
                }
            }

            if (added) await _db.SaveChangesAsync(cancellationToken);
        }
    }
}

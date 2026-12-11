using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;

namespace BomaFiti.Authorization
{
    /// <summary>
    /// Turns old module-level grants (UserModuleAccess) into area-level rows.
    ///
    /// A user who holds a module but has no area rows for it gets full access
    /// to that module's areas - exactly what they had before. It never
    /// touches a module that already has rows, so it cannot undo a deliberate
    /// restriction. Idempotent.
    /// </summary>
    public static class PermissionBackfill
    {
        public static async Task RunAsync(IServiceProvider services)
        {
            var db = services.GetRequiredService<BomaPlatformDbContext>();
            var permissions = services.GetRequiredService<IPermissionService>();
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("PermissionBackfill");

            var userIds = await db.UserModuleAccess.AsNoTracking()
                .Select(a => a.UserId)
                .Distinct()
                .ToListAsync();

            var added = 0;
            foreach (var userId in userIds)
            {
                added += await SyncUserAsync(db, userId);
            }

            if (added > 0)
            {
                logger.LogInformation("Backfilled {Count} permission rows from existing module access.", added);
            }

            foreach (var admin in await userManager.GetUsersInRoleAsync(AppRoles.PlatformAdmin))
            {
                await permissions.EnsurePlatformAdminDefaultsAsync(admin.Id);
            }
        }

        /// <summary>Returns how many rows were created.</summary>
        public static async Task<int> SyncUserAsync(BomaPlatformDbContext db, string userId)
        {
            var held = await db.UserModuleAccess
                .Include(a => a.Module)
                .Where(a => a.UserId == userId)
                .AsNoTracking()
                .ToListAsync();

            var modulesWithRows = (await db.UserPermissions
                    .Where(p => p.UserId == userId)
                    .Select(p => p.ModuleKey)
                    .Distinct()
                    .ToListAsync())
                .ToHashSet();

            var added = 0;

            foreach (var grant in held)
            {
                var module = PermissionCatalogue.FindModule(grant.Module.Key);
                if (module == null || modulesWithRows.Contains(module.Key)) continue;

                foreach (var area in module.Areas)
                {
                    db.UserPermissions.Add(new UserPermission
                    {
                        UserId = userId,
                        ModuleKey = module.Key,
                        AreaKey = area.Key,
                        CanRead = true,
                        CanWrite = (area.Offers & AccessLevels.Write) != 0
                    });
                    added++;
                }

                modulesWithRows.Add(module.Key);
            }

            if (added > 0) await db.SaveChangesAsync();

            return added;
        }
    }
}
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;

namespace BomaFiti.Authorization
{
    public interface IPermissionMatrixService
    {
        /// <summary>The catalogue modules this company has bought - the most it can ever grant.</summary>
        Task<IReadOnlyList<PermissionModule>> GetGrantableModulesAsync(
            int companyId, CancellationToken cancellationToken = default);

        /// <summary>Granted boxes as "module:area:read" / "module:area:write".</summary>
        Task<HashSet<string>> GetGrantedAsync(
            string userId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Replaces a user's grants within allowedModules with what was posted.
        /// Anything outside allowedModules is ignored.
        /// </summary>
        Task SaveAsync(
            string targetUserId,
            IReadOnlyList<PermissionModule> allowedModules,
            IEnumerable<string>? postedGrants,
            string? changedByUserId,
            bool syncLegacyModuleAccess,
            CancellationToken cancellationToken = default);
    }

    public class PermissionMatrixService : IPermissionMatrixService
    {
        private readonly BomaPlatformDbContext _db;

        public PermissionMatrixService(BomaPlatformDbContext db)
        {
            _db = db;
        }

        public async Task<IReadOnlyList<PermissionModule>> GetGrantableModulesAsync(
            int companyId, CancellationToken cancellationToken = default)
        {
            var keys = await _db.CompanyModules.AsNoTracking()
                .Where(cm => cm.CompanyId == companyId)
                .Select(cm => cm.Module.Key)
                .ToListAsync(cancellationToken);

            return PermissionCatalogue.TenantModules
                .Where(m => keys.Contains(m.Key))
                .ToList();
        }

        public async Task<HashSet<string>> GetGrantedAsync(
            string userId, CancellationToken cancellationToken = default)
        {
            var rows = await _db.UserPermissions.AsNoTracking()
                .Where(p => p.UserId == userId)
                .ToListAsync(cancellationToken);

            var granted = new HashSet<string>();

            foreach (var r in rows)
            {
                // Write includes Read, so a Write grant shows both boxes ticked.
                if (r.CanRead || r.CanWrite) granted.Add($"{r.ModuleKey}:{r.AreaKey}:read");
                if (r.CanWrite) granted.Add($"{r.ModuleKey}:{r.AreaKey}:write");
            }

            return granted;
        }

        public async Task SaveAsync(
            string targetUserId,
            IReadOnlyList<PermissionModule> allowedModules,
            IEnumerable<string>? postedGrants,
            string? changedByUserId,
            bool syncLegacyModuleAccess,
            CancellationToken cancellationToken = default)
        {
            var posted = ParsePosted(postedGrants);
            var moduleKeys = allowedModules.Select(m => m.Key).ToHashSet();

            var existing = await _db.UserPermissions
                .Where(p => p.UserId == targetUserId && moduleKeys.Contains(p.ModuleKey))
                .ToListAsync(cancellationToken);

            var existingByKey = existing.ToDictionary(p => (p.ModuleKey, p.AreaKey));

            var changes = new List<string>();
            var holdsAny = new HashSet<string>();
            var now = DateTime.UtcNow;

            foreach (var module in allowedModules)
            {
                foreach (var area in module.Areas)
                {
                    posted.TryGetValue((module.Key, area.Key), out var want);

                    var offersRead = (area.Offers & AccessLevels.Read) != 0;
                    var offersWrite = (area.Offers & AccessLevels.Write) != 0;

                    // A box is honoured only where the area offers it, and
                    // Write always carries Read with it.
                    var write = want.Write && offersWrite;
                    var read = (want.Read && offersRead) || write;

                    if (read || write) holdsAny.Add(module.Key);

                    existingByKey.TryGetValue((module.Key, area.Key), out var row);

                    var before = Describe(row?.CanRead == true, row?.CanWrite == true);
                    var after = Describe(read, write);

                    if (row == null)
                    {
                        // A row is written even when nothing is granted. An
                        // explicit "none" survives the startup defaults,
                        // which only fill in rows that are missing.
                        _db.UserPermissions.Add(new UserPermission
                        {
                            UserId = targetUserId,
                            ModuleKey = module.Key,
                            AreaKey = area.Key,
                            CanRead = read,
                            CanWrite = write,
                            UpdatedByUserId = changedByUserId,
                            UpdatedAtUtc = now
                        });
                    }
                    else if (row.CanRead != read || row.CanWrite != write)
                    {
                        row.CanRead = read;
                        row.CanWrite = write;
                        row.UpdatedByUserId = changedByUserId;
                        row.UpdatedAtUtc = now;
                    }

                    if (before != after)
                    {
                        changes.Add($"{module.Label} / {area.Label}: {before} -> {after}");
                    }
                }
            }

            if (syncLegacyModuleAccess)
            {
                // Keeps the module-level gate (UserModuleAccess) in step: a
                // user holds a module exactly while at least one area in it
                // is ticked.
                var dbModules = await _db.Modules
                    .Where(m => moduleKeys.Contains(m.Key))
                    .ToListAsync(cancellationToken);

                var legacy = await _db.UserModuleAccess
                    .Where(a => a.UserId == targetUserId)
                    .ToListAsync(cancellationToken);

                foreach (var module in allowedModules)
                {
                    var dbModule = dbModules.FirstOrDefault(m => m.Key == module.Key);
                    if (dbModule == null) continue;

                    var held = legacy.FirstOrDefault(a => a.ModuleId == dbModule.Id);

                    if (holdsAny.Contains(module.Key) && held == null)
                    {
                        _db.UserModuleAccess.Add(new UserModuleAccess
                        {
                            UserId = targetUserId,
                            ModuleId = dbModule.Id
                        });
                    }
                    else if (!holdsAny.Contains(module.Key) && held != null)
                    {
                        _db.UserModuleAccess.Remove(held);
                    }
                }
            }

            if (changes.Count > 0)
            {
                var target = await _db.Users.AsNoTracking()
                    .Where(u => u.Id == targetUserId)
                    .Select(u => new { u.CompanyId })
                    .FirstOrDefaultAsync(cancellationToken);

                var summary = string.Join("; ", changes);
                if (summary.Length > 3990) summary = summary.Substring(0, 3990) + "...";

                _db.PermissionChangeLogs.Add(new PermissionChangeLog
                {
                    TargetUserId = targetUserId,
                    ChangedByUserId = changedByUserId,
                    CompanyId = target?.CompanyId,
                    Summary = summary,
                    ChangedAtUtc = now
                });
            }

            // One SaveChanges: the grants, the module gate and the log row
            // land together or not at all.
            await _db.SaveChangesAsync(cancellationToken);
        }

        private static string Describe(bool read, bool write) =>
            write ? "read + write" : read ? "read" : "none";

        private static Dictionary<(string Module, string Area), (bool Read, bool Write)> ParsePosted(
            IEnumerable<string>? grants)
        {
            var result = new Dictionary<(string Module, string Area), (bool Read, bool Write)>();

            foreach (var grant in grants ?? Enumerable.Empty<string>())
            {
                var parts = grant.Split(':');
                if (parts.Length != 3) continue;

                var key = (parts[0], parts[1]);
                result.TryGetValue(key, out var current);

                if (parts[2] == "read") current.Read = true;
                else if (parts[2] == "write") current.Write = true;
                else continue;

                result[key] = current;
            }

            return result;
        }
    }
}
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using Trustline.Boma.Data;

namespace BomaFiti.Services.Sms
{
    /// <summary>
    /// A selectable recipient group, whether stored or computed.
    ///
    /// Both kinds are presented identically to the user - they should not
    /// have to understand the distinction to pick "All active users" versus
    /// "Ward 3 Customers". The Key encodes which kind it is so the resolver
    /// knows how to expand it.
    /// </summary>
    public record RecipientGroupOption(
        string Key,
        string Name,
        string Description,
        int MemberCount,
        bool IsDynamic,
        bool IsAvailable);

    /// <summary>
    /// The outcome of expanding one or more groups into real numbers.
    ///
    /// SkippedNoNumber is reported separately and deliberately: most existing
    /// users have no phone number recorded, so a dynamic group can resolve to
    /// far fewer recipients than its name suggests. Silently sending to
    /// whoever happens to have a number would leave the sender believing they
    /// reached everyone.
    /// </summary>
    public record ResolvedRecipients(
        IReadOnlyList<string> Mobiles,
        int SkippedNoNumber,
        int SkippedInvalidNumber,
        IReadOnlyList<string> SkippedNames);

    public interface IRecipientResolver
    {
        /// <summary>Every group this company can send to, with live member counts.</summary>
        Task<IReadOnlyList<RecipientGroupOption>> GetGroupsAsync(
            int companyId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Expands the selected group keys into a de-duplicated list of
        /// normalised numbers.
        /// </summary>
        Task<ResolvedRecipients> ResolveAsync(
            int companyId, IEnumerable<string> groupKeys, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Expands group selections into concrete recipient numbers.
    ///
    /// TWO KINDS OF GROUP:
    ///
    ///   DYNAMIC - resolved by query at send time. "All active users" means
    ///     whoever is active right now, so a new hire is included without
    ///     anyone maintaining a list. Keys are prefixed "dyn:".
    ///
    ///   STATIC - an explicit stored membership list from the address book,
    ///     typically CSV-imported. Keys are prefixed "grp:" followed by the
    ///     group id.
    ///
    /// Storing dynamic membership would let it go stale; querying static
    /// membership is impossible since there is no rule to query by. Hence
    /// both, resolved through one interface so callers do not care which is
    /// which.
    ///
    /// TENANT ISOLATION: every query filters on companyId. A group key
    /// arriving from the client is never trusted to imply a company - the
    /// company comes from the caller's own context.
    /// </summary>
    public class RecipientResolver : IRecipientResolver
    {
        private readonly BomaPlatformDbContext _db;
        private readonly BomaDbContext _boma;
        private readonly UserManager<ApplicationUser> _userManager;

        // Dynamic group keys. Constants rather than magic strings so a typo
        // in one place fails to compile rather than silently resolving to an
        // empty group.
        public const string AllUsers = "dyn:all-users";
        public const string ActiveUsers = "dyn:active-users";
        public const string CompanyAdmins = "dyn:admins";
        public const string ModulePrefix = "dyn:module:";
        public const string Customers = "dyn:customers";
        public const string ActiveTenants = "dyn:active-tenants";

        public RecipientResolver(BomaPlatformDbContext db, BomaDbContext boma, UserManager<ApplicationUser> userManager)
        {
            _db = db;
            _boma = boma;
            _userManager = userManager;
        }

        public async Task<IReadOnlyList<RecipientGroupOption>> GetGroupsAsync(
            int companyId, CancellationToken cancellationToken = default)
        {
            var options = new List<RecipientGroupOption>();

            var users = await _db.Users
                .Where(u => u.CompanyId == companyId)
                .ToListAsync(cancellationToken);

            var activeUsers = users
                .Where(u => u.LockoutEnd == null || u.LockoutEnd <= DateTimeOffset.UtcNow)
                .ToList();

            options.Add(new RecipientGroupOption(
                AllUsers, "All company users",
                "Everyone with an account, including deactivated",
                users.Count, true, users.Count > 0));

            options.Add(new RecipientGroupOption(
                ActiveUsers, "Active users only",
                "Excludes deactivated accounts",
                activeUsers.Count, true, activeUsers.Count > 0));

            // Admin membership needs a role lookup per user rather than a
            // simple column filter, so it is computed here rather than in the
            // query above.
            var adminCount = 0;
            foreach (var u in users)
            {
                if (await _userManager.IsInRoleAsync(u, AppRoles.Owner))
                {
                    adminCount++;
                }
            }

            options.Add(new RecipientGroupOption(
                CompanyAdmins, "Company administrators",
                "Users who can manage the team and settings",
                adminCount, true, adminCount > 0));

            var activeTenantCount = await _boma.Tenants
                .CountAsync(t => t.CompanyId == companyId && t.Phone != null && t.Phone != "" &&
                    _boma.Leases.Any(l => l.TenantId == t.Id && l.IsActive), cancellationToken);
            options.Add(new RecipientGroupOption(
                ActiveTenants, "Tenants with active leases",
                "Current tenants with a phone number on file",
                activeTenantCount, true, activeTenantCount > 0));

            // One group per module the company actually has. Modules they do
            // not have are omitted entirely rather than shown empty, since
            // offering to message "IDS users" when IDS is not enabled would
            // be confusing.
            var companyModules = await _db.CompanyModules
                .Where(cm => cm.CompanyId == companyId)
                .Include(cm => cm.Module)
                .Select(cm => cm.Module)
                .ToListAsync(cancellationToken);

            var userIds = users.Select(u => u.Id).ToList();

            var grants = await _db.UserModuleAccess
                .Where(uma => userIds.Contains(uma.UserId))
                .ToListAsync(cancellationToken);

            foreach (var module in companyModules)
            {
                var count = grants.Count(g => g.ModuleId == module.Id);

                options.Add(new RecipientGroupOption(
                    ModulePrefix + module.Key,
                    $"{module.Name} users",
                    $"Users granted access to {module.Name}",
                    count, true, count > 0));
            }

            // Placeholder. Listed but unavailable so the capability is
            // visible without pretending it works - showing nothing would
            // make it look forgotten rather than pending.
            options.Add(new RecipientGroupOption(
                Customers, "Customers",
                "Available once the ERP module is built",
                0, true, false));

            // Static groups from the address book.
            var staticGroups = await _db.ContactGroups
                .Where(g => g.CompanyId == companyId)
                .Select(g => new
                {
                    g.Id,
                    g.Name,
                    g.Description,
                    Count = g.Members.Count(m => m.Contact.IsActive)
                })
                .ToListAsync(cancellationToken);

            foreach (var g in staticGroups)
            {
                options.Add(new RecipientGroupOption(
                    $"grp:{g.Id}", g.Name,
                    g.Description ?? "Address book group",
                    g.Count, false, g.Count > 0));
            }

            return options;
        }

        public async Task<ResolvedRecipients> ResolveAsync(
            int companyId, IEnumerable<string> groupKeys, CancellationToken cancellationToken = default)
        {
            // Collected into a set so that selecting overlapping groups - an
            // employee who is also in a customer list - sends once and bills
            // once, rather than duplicating.
            var mobiles = new HashSet<string>();
            var skippedNoNumber = 0;
            var skippedInvalid = 0;
            var skippedNames = new List<string>();

            var keys = groupKeys?.ToList() ?? new List<string>();

            var needsUsers = keys.Any(k => k.StartsWith("dyn:") && k != Customers && k != ActiveTenants);

            List<ApplicationUser> users = new();
            if (needsUsers)
            {
                users = await _db.Users
                    .Where(u => u.CompanyId == companyId)
                    .ToListAsync(cancellationToken);
            }

            foreach (var key in keys)
            {
                if (key == Customers)
                {
                    // Not built yet - selecting it contributes nothing rather
                    // than throwing, since the UI already marks it unavailable.
                    continue;
                }
                if (key == ActiveTenants)
                {
                    var tenants = await _boma.Tenants
                        .Where(t => t.CompanyId == companyId &&
                            _boma.Leases.Any(l => l.TenantId == t.Id && l.IsActive))
                        .ToListAsync(cancellationToken);
                    foreach (var tenant in tenants)
                    {
                        if (string.IsNullOrWhiteSpace(tenant.Phone))
                        {
                            skippedNoNumber++;
                            skippedNames.Add(tenant.Name);
                            continue;
                        }

                        var normalized = PhoneNumberNormalizer.Normalize(tenant.Phone);
                        if (normalized.IsValid) mobiles.Add(normalized.Normalized!);
                        else
                        {
                            skippedInvalid++;
                            skippedNames.Add(tenant.Name);
                        }
                    }
                    continue;
                }

                if (key == AllUsers)
                {
                    AddUsers(users, mobiles, ref skippedNoNumber, ref skippedInvalid, skippedNames);
                }
                else if (key == ActiveUsers)
                {
                    var active = users
                        .Where(u => u.LockoutEnd == null || u.LockoutEnd <= DateTimeOffset.UtcNow)
                        .ToList();
                    AddUsers(active, mobiles, ref skippedNoNumber, ref skippedInvalid, skippedNames);
                }
                else if (key == CompanyAdmins)
                {
                    var admins = new List<ApplicationUser>();
                    foreach (var u in users)
                    {
                        if (await _userManager.IsInRoleAsync(u, AppRoles.Owner))
                        {
                            admins.Add(u);
                        }
                    }
                    AddUsers(admins, mobiles, ref skippedNoNumber, ref skippedInvalid, skippedNames);
                }
                else if (key.StartsWith(ModulePrefix))
                {
                    var moduleKey = key.Substring(ModulePrefix.Length);

                    var module = await _db.Modules
                        .FirstOrDefaultAsync(m => m.Key == moduleKey, cancellationToken);

                    if (module == null) continue;

                    var grantedIds = await _db.UserModuleAccess
                        .Where(uma => uma.ModuleId == module.Id)
                        .Select(uma => uma.UserId)
                        .ToListAsync(cancellationToken);

                    var granted = users.Where(u => grantedIds.Contains(u.Id)).ToList();
                    AddUsers(granted, mobiles, ref skippedNoNumber, ref skippedInvalid, skippedNames);
                }
                else if (key.StartsWith("grp:") && int.TryParse(key.Substring(4), out var groupId))
                {
                    // The CompanyId check is the tenant guard: without it, a
                    // crafted group key could pull another company's contacts.
                    var contacts = await _db.ContactGroupMembers
                        .Where(m => m.ContactGroupId == groupId
                                 && m.ContactGroup.CompanyId == companyId
                                 && m.Contact.IsActive)
                        .Select(m => m.Contact)
                        .ToListAsync(cancellationToken);

                    foreach (var c in contacts)
                    {
                        // Contacts are stored already normalised, so this is
                        // a safety net rather than the primary normalisation.
                        var result = PhoneNumberNormalizer.Normalize(c.Mobile);
                        if (result.IsValid)
                        {
                            mobiles.Add(result.Normalized!);
                        }
                        else
                        {
                            skippedInvalid++;
                            skippedNames.Add(c.Name);
                        }
                    }
                }
            }

            return new ResolvedRecipients(
                mobiles.ToList(), skippedNoNumber, skippedInvalid, skippedNames);
        }

        /// <summary>
        /// Adds users' phone numbers to the set, counting those that cannot
        /// be reached and recording their names so the UI can say exactly who
        /// was left out rather than only how many.
        /// </summary>
        private static void AddUsers(
            List<ApplicationUser> users,
            HashSet<string> mobiles,
            ref int skippedNoNumber,
            ref int skippedInvalid,
            List<string> skippedNames)
        {
            foreach (var u in users)
            {
                if (string.IsNullOrWhiteSpace(u.PhoneNumber))
                {
                    skippedNoNumber++;
                    skippedNames.Add(u.FullName);
                    continue;
                }

                var result = PhoneNumberNormalizer.Normalize(u.PhoneNumber);

                if (result.IsValid)
                {
                    mobiles.Add(result.Normalized!);
                }
                else
                {
                    skippedInvalid++;
                    skippedNames.Add(u.FullName);
                }
            }
        }
    }
}

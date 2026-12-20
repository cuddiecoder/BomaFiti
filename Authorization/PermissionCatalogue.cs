using System;
using System.Collections.Generic;
using System.Linq;

namespace BomaFiti.Authorization
{
    [Flags]
    public enum AccessLevels
    {
        None = 0,
        Read = 1,
        Write = 2,
        Both = Read | Write
    }

    /// <summary>One sub-part of a module, as shown in the permission matrix.</summary>
    public record PermissionArea(string Key, string Label, AccessLevels Offers);

    public record PermissionModule(string Key, string Label, IReadOnlyList<PermissionArea> Areas);

    /// <summary>
    /// The single source of truth for what can be granted. The permission
    /// matrix, the sidebar and the policy checks all read from here, so adding
    /// an area in one place adds it everywhere.
    ///
    /// Offers says which boxes an area shows. A send page has nothing to read,
    /// so it offers Write only; a report has nothing to write, so it offers
    /// Read only.
    /// </summary>
    public static class PermissionCatalogue
    {
        public const string ConsoleKey = "console";
        public const string AccountKey = "account";


        /// <summary>
        /// Legacy areas that remain unavailable to platform support staff.
        /// Format is "module:area".
        /// </summary>
        public static readonly IReadOnlySet<string> PlatformRestricted = new HashSet<string>();

        /// <summary>
        /// Operator console areas. Company and billing administration are
        /// independently grantable; communication sending can be delegated.
        /// </summary>
        public static readonly PermissionModule Console = new(ConsoleKey, "Operator console", new PermissionArea[]
        {
            new("overview", "Overview", AccessLevels.Read),
            new("companies",    "Companies",    AccessLevels.Both),
            new("billing",      "Company Billing", AccessLevels.Both),
            new("communications", "Communications", AccessLevels.Both),
        });

        public static readonly PermissionModule Account = new(AccountKey, "Account", new PermissionArea[]
        {
            new("platform-settings", "Platform Settings", AccessLevels.Both),
            new("mpesa-reconciliation", "M-Pesa Reconciliation", AccessLevels.Both),
            new("staff", "Staff", AccessLevels.Both),
        });

        public static readonly IReadOnlyList<PermissionModule> TenantModules = new List<PermissionModule>
        {
            new("boma", "Property Management", new PermissionArea[]
            {
                new("properties",       "Properties & Units", AccessLevels.Both),
                new("unit-types",       "Unit Types",         AccessLevels.Both),
                new("tenants",          "Tenants",            AccessLevels.Both),
                new("leases",           "Leases & Deposits",  AccessLevels.Both),
                new("meter-readings",   "Meter Readings",     AccessLevels.Both),
                new("water-rate",       "Water Rate",         AccessLevels.Both),
                new("charge-types",     "Charge Types",       AccessLevels.Both),
                new("lease-charges",    "Mid-month Charges",  AccessLevels.Both),
                new("maintenance",      "Maintenance",        AccessLevels.Both),
                new("expenses",         "Expenses",           AccessLevels.Both),
                new("invoices",         "Invoices",           AccessLevels.Both),
                new("billing-settings", "Billing & notices",  AccessLevels.Both),
                new("payments",         "Payments",           AccessLevels.Both),
                new("reports",          "Reports",            AccessLevels.Read),
                new("communications",   "Communications",     AccessLevels.Both),
            }),

        };

        public static PermissionModule? FindModule(string key) => key switch
        {
            ConsoleKey => Console,
            AccountKey => Account,
            _ => TenantModules.FirstOrDefault(m => m.Key == key)
        };

        public static PermissionArea? FindArea(string moduleKey, string areaKey) =>
            FindModule(moduleKey)?.Areas.FirstOrDefault(a => a.Key == areaKey);
    }
}

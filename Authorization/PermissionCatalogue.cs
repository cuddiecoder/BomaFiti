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


        /// <summary>
        /// Areas a platform admin may never use inside a tenant, whatever is
        /// ticked: they move money. Format is "module:area". To allow staff
        /// into one, delete its entry here.
        /// </summary>
     public static readonly IReadOnlySet<string> PlatformRestricted = new HashSet<string>
        {
            "communications:airtime",
            "communications:top-up"
        };

        /// <summary>
        /// Operator-console sections that can be delegated to platform admins.
        /// Platform Settings, own-account Airtime, M-Pesa Reconciliation and
        /// Staff are deliberately absent - they stay SuperAdmin-only.
        /// </summary>
        public static readonly PermissionModule Console = new(ConsoleKey, "Operator console", new PermissionArea[]
        {
            new("companies",    "Companies",    AccessLevels.Both),
            new("sms-accounts", "SMS Accounts", AccessLevels.Both),
            new("shop",         "Shop",         AccessLevels.Both),
            new("orders",       "Orders",       AccessLevels.Both),
            new("enquiries",    "Enquiries",    AccessLevels.Both),
        });

        public static readonly IReadOnlyList<PermissionModule> TenantModules = new List<PermissionModule>
        {
            new("communications", "Communications", new PermissionArea[]
            {
                new("send-single",  "Send Single SMS", AccessLevels.Write),
                new("send-bulk",    "Send Bulk SMS",   AccessLevels.Write),
                new("send-group",   "Send Group SMS",  AccessLevels.Write),
                new("send-custom",  "Send Custom SMS", AccessLevels.Write),
                new("outbox",       "Outbox",          AccessLevels.Read),
                new("address-book", "Address Book",    AccessLevels.Both),
                new("bulk-email",   "Bulk Email",      AccessLevels.Both),
                new("templates",    "Templates",       AccessLevels.Both),
                new("reports",      "Reports",         AccessLevels.Read),
                new("airtime",      "Send Airtime",    AccessLevels.Both),
                new("top-up",       "Top Up Units",    AccessLevels.Both),
            }),

                        new("boma", "Boma Fiti", new PermissionArea[]
            {
                new("properties",       "Properties & Units", AccessLevels.Both),
                new("unit-types",       "Unit Types",         AccessLevels.Both),
                new("tenants",          "Tenants",            AccessLevels.Both),
                new("leases",           "Leases & Deposits",  AccessLevels.Both),
                new("meter-readings",   "Meter Readings",     AccessLevels.Both),
                new("water-rate",       "Water Rate",         AccessLevels.Both),
                new("charge-types",     "Charge Types",       AccessLevels.Both),
                new("lease-charges",    "Mid-month Charges",  AccessLevels.Both),
                new("invoices",         "Invoices",           AccessLevels.Both),
                new("billing-settings", "Billing Settings",   AccessLevels.Both),
                new("payments",         "Payments",           AccessLevels.Both),
                new("reports",          "Reports",            AccessLevels.Read),
            }),

            new("erp", "ERP", new PermissionArea[]
            {
                new("financial",       "Financial Management", AccessLevels.Both),
                new("order-to-cash",   "Order to Cash",        AccessLevels.Both),
                new("procure-to-pay",  "Procure to Pay",       AccessLevels.Both),
                new("inventory",       "Inventory",            AccessLevels.Both),
                new("projects",        "Projects",             AccessLevels.Both),
                new("demand-planning", "Demand Planning",      AccessLevels.Both),
            }),
            new("ids", "IDS", new PermissionArea[]
            {
                new("alerts",     "Alerts",     AccessLevels.Both),
                new("incidents",  "Incidents",  AccessLevels.Both),
                new("monitoring", "Monitoring", AccessLevels.Read),
            }),
            new("cyber-academy", "Cyber Academy", new PermissionArea[]
            {
                new("courses",  "Courses",     AccessLevels.Both),
                new("progress", "My Progress", AccessLevels.Read),
            }),
        };

        public static PermissionModule? FindModule(string key) =>
            key == ConsoleKey ? Console : TenantModules.FirstOrDefault(m => m.Key == key);

        public static PermissionArea? FindArea(string moduleKey, string areaKey) =>
            FindModule(moduleKey)?.Areas.FirstOrDefault(a => a.Key == areaKey);
    }
}
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Authorization;
using Trustline.Boma.Data;
using Trustline.Boma.Models;

namespace BomaFiti.Areas.Dashboard.Controllers
{
    [Area("Dashboard")]
    [Authorize(Roles = AppRoles.Owner + "," + AppRoles.Staff + "," + AppRoles.AnyPlatform)]
    public class OverviewController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly BomaPlatformDbContext _db;
        private readonly BomaDbContext _bomaDb;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly IPermissionService _permissions;
        private readonly ICurrentPropertyScope _propertyScope;

        public OverviewController(
            UserManager<ApplicationUser> userManager,
            BomaPlatformDbContext db,
            BomaDbContext bomaDb,
            ICurrentCompanyContext companyContext,
            IPermissionService permissions,
            ICurrentPropertyScope propertyScope)
        {
            _userManager = userManager;
            _db = db;
            _bomaDb = bomaDb;
            _companyContext = companyContext;
            _permissions = permissions;
            _propertyScope = propertyScope;
        }

        public async Task<IActionResult> Index()
        {
            var signedInUser = await _userManager.GetUserAsync(User);
            if (signedInUser == null) return Challenge();
            var firstName = !string.IsNullOrWhiteSpace(signedInUser.FullName)
                ? signedInUser.FullName.Split(' ')[0]
                : "there";
            ViewData["Title"] = $"Welcome, {firstName}";

            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null)
            {
                return RedirectToAction("Index", "Overview", new { area = "SuperAdmin" });
            }

            var company = await _db.Companies.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == companyId.Value);
            if (company == null) return Forbid();

            var isActingAs = await _companyContext.IsActingAsAsync();
            var isAdmin = isActingAs || User.IsInRole(AppRoles.Owner);

            var enabledModuleIds = await _db.CompanyModules.AsNoTracking()
                .Where(cm => cm.CompanyId == companyId.Value)
                .Select(cm => cm.ModuleId)
                .ToListAsync();

            if (!isAdmin)
            {
                var accessibleModuleIds = await _db.UserModuleAccess.AsNoTracking()
                    .Where(access => access.UserId == signedInUser.Id)
                    .Select(access => access.ModuleId)
                    .ToListAsync();
                enabledModuleIds = enabledModuleIds.Intersect(accessibleModuleIds).ToList();
            }

            var modules = await _db.Modules.AsNoTracking()
                .Where(module => enabledModuleIds.Contains(module.Id))
                .OrderBy(module => module.Name)
                .ToListAsync();

            var model = new CompanyOverviewViewModel
            {
                CompanyName = company.Name,
                IsAdmin = isAdmin,
                ModulesEnabledCount = modules.Count,
                TeamMemberCount = isAdmin
                    ? await _db.Users.CountAsync(user => user.CompanyId == companyId.Value && user.TenantId == null)
                    : null,
                CompanyCreatedAtUtc = company.CreatedAtUtc,
                SummaryMonth = DateTime.UtcNow.ToString("MMMM yyyy"),
                PropertyScopeLabel = _propertyScope.SelectedPropertyName ?? "All allowed properties"
            };

            foreach (var module in modules)
            {
                var summary = new CompanyModuleSummary
                {
                    Key = module.Key,
                    Name = module.Name,
                    Description = module.Description,
                    Url = ModuleUrl(module.Key)
                };

                if (string.Equals(module.Key, "boma", StringComparison.OrdinalIgnoreCase))
                {
                    var canViewProperties = isAdmin || await _permissions.HasAccessAsync(
                        User, "boma", "properties", AccessLevels.Read);
                    var canViewLeases = isAdmin || await _permissions.HasAccessAsync(
                        User, "boma", "leases", AccessLevels.Read);
                    var canViewInvoices = isAdmin ||
                        await _permissions.HasAccessAsync(User, "boma", "invoices", AccessLevels.Read) ||
                        await _permissions.HasAccessAsync(User, "boma", "reports", AccessLevels.Read);
                    var canViewPayments = isAdmin ||
                        await _permissions.HasAccessAsync(User, "boma", "payments", AccessLevels.Read) ||
                        await _permissions.HasAccessAsync(User, "boma", "reports", AccessLevels.Read);

                    if (canViewProperties || canViewLeases || canViewInvoices || canViewPayments)
                        summary.Boma = await GetBomaSummaryAsync(
                            companyId.Value, _propertyScope.PropertyIds, canViewProperties, canViewLeases, canViewInvoices, canViewPayments);
                }

                if (string.Equals(module.Key, "communications", StringComparison.OrdinalIgnoreCase))
                {
                    var canViewUnits = isAdmin || await _permissions.HasAccessAsync(
                        User, "communications", "top-up", AccessLevels.Read);
                    var canViewMessages = isAdmin ||
                        await _permissions.HasAccessAsync(User, "communications", "outbox", AccessLevels.Read) ||
                        await _permissions.HasAccessAsync(User, "communications", "reports", AccessLevels.Read);

                    if (canViewUnits || canViewMessages)
                        summary.Communications = await GetCommunicationsSummaryAsync(
                            companyId.Value, canViewUnits, canViewMessages);
                }

                model.Modules.Add(summary);
            }

            return View(model);
        }

        private async Task<BomaOverviewSummary> GetBomaSummaryAsync(
            int companyId, int[] propertyIds, bool includeProperties, bool includeLeases, bool includeInvoices, bool includePayments)
        {
            var now = DateTime.UtcNow;
            var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var nextMonth = monthStart.AddMonths(1);
            var units = _bomaDb.Units.AsNoTracking()
                .Where(unit => unit.Property.CompanyId == companyId && propertyIds.Contains(unit.PropertyId));

            var summary = new BomaOverviewSummary();

            if (includeProperties)
            {
                summary.Properties = await _bomaDb.Properties.CountAsync(property => property.CompanyId == companyId && propertyIds.Contains(property.Id));
                summary.Units = await units.CountAsync();
                summary.OccupiedUnits = await units.CountAsync(unit => unit.Status == UnitStatus.Occupied);
                summary.VacantUnits = await units.CountAsync(unit => unit.Status == UnitStatus.Vacant);
                summary.MaintenanceUnits = await units.CountAsync(unit => unit.Status == UnitStatus.UnderMaintenance);
            }

            if (includeLeases)
                summary.ActiveLeases = await _bomaDb.Leases.CountAsync(lease =>
                    lease.IsActive && lease.Unit.Property.CompanyId == companyId && propertyIds.Contains(lease.Unit.PropertyId));

            if (includeInvoices)
                summary.OutstandingBalance = await _bomaDb.Invoices.AsNoTracking()
                    .Where(invoice => invoice.CompanyId == companyId &&
                        invoice.Status != InvoiceStatus.Void && invoice.TotalAmount > invoice.AmountPaid &&
                        propertyIds.Contains(invoice.Lease.Unit.PropertyId))
                    .SumAsync(invoice => invoice.TotalAmount - invoice.AmountPaid);

            if (includePayments)
            {
                summary.CollectionsThisMonth = await _bomaDb.Payments.AsNoTracking()
                    .Where(payment => payment.CompanyId == companyId &&
                        payment.Status == PaymentStatus.Posted &&
                        payment.ReceivedDate >= monthStart && payment.ReceivedDate < nextMonth &&
                        payment.LeaseId.HasValue && propertyIds.Contains(payment.Lease!.Unit.PropertyId))
                    .SumAsync(payment => (decimal?)payment.Amount) ?? 0;

                for (var offset = 5; offset >= 0; offset--)
                {
                    var start = monthStart.AddMonths(-offset);
                    var end = start.AddMonths(1);
                    var amount = await _bomaDb.Payments.AsNoTracking()
                        .Where(payment => payment.CompanyId == companyId && payment.Status == PaymentStatus.Posted &&
                            payment.ReceivedDate >= start && payment.ReceivedDate < end && payment.LeaseId.HasValue &&
                            propertyIds.Contains(payment.Lease!.Unit.PropertyId))
                        .SumAsync(payment => (decimal?)payment.Amount) ?? 0;
                    summary.MonthlyCollections.Add(new MonthlyCollectionPoint { Month = start.ToString("MMM"), Amount = amount });
                }
            }

            return summary;
        }

        private async Task<CommunicationsOverviewSummary> GetCommunicationsSummaryAsync(
            int companyId, bool includeUnits, bool includeMessages)
        {
            var now = DateTime.UtcNow;
            var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var messages = _db.SmsMessages.AsNoTracking()
                .Where(message => message.CompanyId == companyId && message.CreatedAtUtc >= monthStart);

            var summary = new CommunicationsOverviewSummary();
            if (includeUnits)
                summary.SmsUnits = await _db.SmsAccounts.AsNoTracking()
                    .Where(account => account.CompanyId == companyId)
                    .Select(account => (decimal?)account.UnitBalance)
                    .FirstOrDefaultAsync() ?? 0;

            if (includeMessages)
            {
                summary.MessagesThisMonth = await messages.CountAsync();
                summary.DeliveredThisMonth = await messages.CountAsync(
                    message => message.Status == SmsDeliveryStatus.Delivered);
            }

            return summary;
        }

        private static string? ModuleUrl(string key) => key.ToLowerInvariant() switch
        {
            "boma" => "/Boma/Properties",
            "communications" => "/Communications/Sms",
            _ => null
        };
    }

    public class CompanyOverviewViewModel
    {
        public string? CompanyName { get; set; }
        public bool IsAdmin { get; set; }
        public int ModulesEnabledCount { get; set; }
        public int? TeamMemberCount { get; set; }
        public DateTime? CompanyCreatedAtUtc { get; set; }
        public string SummaryMonth { get; set; } = string.Empty;
        public string PropertyScopeLabel { get; set; } = "All allowed properties";
        public List<CompanyModuleSummary> Modules { get; set; } = new();
    }

    public class CompanyModuleSummary
    {
        public string Key { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string? Url { get; set; }
        public BomaOverviewSummary? Boma { get; set; }
        public CommunicationsOverviewSummary? Communications { get; set; }
    }

    public class BomaOverviewSummary
    {
        public int? Properties { get; set; }
        public int? Units { get; set; }
        public int? OccupiedUnits { get; set; }
        public int? VacantUnits { get; set; }
        public int? MaintenanceUnits { get; set; }
        public int? ActiveLeases { get; set; }
        public decimal? OutstandingBalance { get; set; }
        public decimal? CollectionsThisMonth { get; set; }
        public List<MonthlyCollectionPoint> MonthlyCollections { get; set; } = new();
    }

    public class MonthlyCollectionPoint
    {
        public string Month { get; set; } = string.Empty;
        public decimal Amount { get; set; }
    }

    public class CommunicationsOverviewSummary
    {
        public decimal? SmsUnits { get; set; }
        public int? MessagesThisMonth { get; set; }
        public int? DeliveredThisMonth { get; set; }
    }
}

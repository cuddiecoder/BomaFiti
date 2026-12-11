using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using Trustline.Boma.Services;
using BomaFiti.Services;
using BomaFiti.Services.Boma;
using BomaTenant = Trustline.Boma.Models.Tenant;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    public class ReportsController : Controller
    {
        private readonly IBomaReportService _reports;
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;

        public ReportsController(
            IBomaReportService reports,
            BomaDbContext boma,
            ICurrentCompanyContext companyContext)
        {
            _reports = reports;
            _boma = boma;
            _companyContext = companyContext;
        }

        [HttpGet]
        public IActionResult Index()
        {
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> Collections(DateTime? from, DateTime? to, int? propertyId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var payments = await CollectionsQuery(companyId.Value, from, to, propertyId, ct);
            var rows = payments.GroupBy(p => new
                {
                    Day = p.ReceivedDate.Date,
                    p.Method,
                    Property = p.Lease?.Unit.Property.Name ?? "Unallocated"
                })
                .Select(g => new CollectionReportRow(g.Key.Day, g.Key.Method, g.Key.Property, g.Count(), g.Sum(p => p.Amount)))
                .OrderBy(r => r.Day).ThenBy(r => r.Property).ThenBy(r => r.Method).ToList();
            return View(new CollectionsReportViewModel
            {
                Rows = rows, Properties = await ActiveProperties(companyId.Value, ct),
                From = from, To = to, PropertyId = propertyId
            });
        }

        [HttpGet]
        public async Task<IActionResult> CollectionsCsv(DateTime? from, DateTime? to, int? propertyId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var payments = await CollectionsQuery(companyId.Value, from, to, propertyId, ct);
            var rows = payments.GroupBy(p => new { Day = p.ReceivedDate.Date, p.Method, Property = p.Lease?.Unit.Property.Name ?? "Unallocated" })
                .Select(g => new CollectionReportRow(g.Key.Day, g.Key.Method, g.Key.Property, g.Count(), g.Sum(p => p.Amount)))
                .OrderBy(r => r.Day).ThenBy(r => r.Property).ThenBy(r => r.Method);
            var bytes = BomaExcelCsv.Create(new[] { "Date", "Method", "Property", "Payments", "Collected" },
                rows.Select(r => new object?[] { r.Day, r.Method.ToString(), r.Property, r.Count, r.Total }));
            return File(bytes, "text/csv; charset=utf-8", $"collections-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        [HttpGet]
        public async Task<IActionResult> RentRoll(int? propertyId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            return View(await BuildRentRoll(companyId.Value, propertyId, ct));
        }

        [HttpGet]
        public async Task<IActionResult> RentRollCsv(int? propertyId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var model = await BuildRentRoll(companyId.Value, propertyId, ct);
            var bytes = BomaExcelCsv.Create(
                new[] { "Property", "Unit", "House type", "Occupancy", "Tenant", "Phone", "Monthly rent", "Lease end", "Balance" },
                model.Rows.Select(r => new object?[] { r.Property, r.Unit, r.UnitType, r.Occupancy,
                    r.Tenant, r.Phone, r.Rent, r.LeaseEnd, r.Balance }));
            return File(bytes, "text/csv; charset=utf-8", $"rent-roll-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        [HttpGet]
        public async Task<IActionResult> Occupancy(int? propertyId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            return View(await BuildOccupancy(companyId.Value, propertyId, ct));
        }

        [HttpGet]
        public async Task<IActionResult> OccupancyCsv(int? propertyId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var model = await BuildOccupancy(companyId.Value, propertyId, ct);
            var bytes = BomaExcelCsv.Create(new[] { "Property", "Total units", "Occupied", "Vacant", "Maintenance", "Occupancy rate" },
                model.Rows.Select(r => new object?[] { r.Property, r.Total, r.Occupied, r.Vacant, r.Maintenance, r.OccupancyRate }));
            return File(bytes, "text/csv; charset=utf-8", $"occupancy-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        [HttpGet]
        public async Task<IActionResult> WaterUsage(int? propertyId, DateTime? fromMonth, DateTime? toMonth, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            return View(await BuildWaterUsage(companyId.Value, propertyId, fromMonth, toMonth, ct));
        }

        [HttpGet]
        public async Task<IActionResult> WaterUsageCsv(int? propertyId, DateTime? fromMonth, DateTime? toMonth, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var model = await BuildWaterUsage(companyId.Value, propertyId, fromMonth, toMonth, ct);
            var bytes = BomaExcelCsv.Create(new[] { "Property", "Unit", "House type", "Month", "Read date", "Previous reading", "Current reading", "Units used", "Estimated", "Meter reset", "Invoice" },
                model.Rows.Select(r => new object?[] { r.Property, r.Unit, r.UnitType, r.Month, r.ReadDate,
                    r.Previous, r.Current, r.Used, r.Estimated, r.MeterReset, r.Invoice }));
            return File(bytes, "text/csv; charset=utf-8", $"water-usage-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        [HttpGet]
        public async Task<IActionResult> TenantStatement(int? tenantId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            return View(await BuildTenantStatement(companyId.Value, tenantId, ct));
        }

        [HttpGet]
        public async Task<IActionResult> TenantStatementCsv(int? tenantId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var model = await BuildTenantStatement(companyId.Value, tenantId, ct);
            var bytes = BomaExcelCsv.Create(new[] { "Date", "Type", "Reference", "Description", "Debit", "Credit", "Balance" },
                model.Rows.Select(r => new object?[] { r.Date, r.Type, r.Reference, r.Description, r.Debit, r.Credit, r.Balance }));
            return File(bytes, "text/csv; charset=utf-8", $"tenant-statement-{tenantId}-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        private async Task<List<Payment>> CollectionsQuery(int companyId, DateTime? from, DateTime? to, int? propertyId, CancellationToken ct)
        {
            var query = _boma.Payments.AsNoTracking()
                .Include(p => p.Lease).ThenInclude(l => l!.Unit).ThenInclude(u => u.Property)
                .Where(p => p.CompanyId == companyId && p.Status == PaymentStatus.Posted);
            if (from != null) query = query.Where(p => p.ReceivedDate >= from.Value.Date);
            if (to != null) query = query.Where(p => p.ReceivedDate < to.Value.Date.AddDays(1));
            if (propertyId != null) query = query.Where(p => p.Lease != null && p.Lease.Unit.PropertyId == propertyId);
            return await query.OrderBy(p => p.ReceivedDate).ToListAsync(ct);
        }

        private Task<List<Property>> ActiveProperties(int companyId, CancellationToken ct) =>
            _boma.Properties.AsNoTracking().Where(p => p.CompanyId == companyId && p.IsActive)
                .OrderBy(p => p.Name).ToListAsync(ct);

        private async Task<RentRollViewModel> BuildRentRoll(int companyId, int? propertyId, CancellationToken ct)
        {
            var units = await _boma.Units.AsNoTracking().Include(u => u.Property).Include(u => u.UnitType)
                .Where(u => u.Property.CompanyId == companyId && u.Property.IsActive && (propertyId == null || u.PropertyId == propertyId))
                .OrderBy(u => u.Property.Name).ThenBy(u => u.UnitNumber).ToListAsync(ct);
            var unitIds = units.Select(u => u.Id).ToList();
            var leases = await _boma.Leases.AsNoTracking().Include(l => l.Tenant)
                .Where(l => l.IsActive && unitIds.Contains(l.UnitId)).OrderByDescending(l => l.StartDate).ToListAsync(ct);
            var leaseByUnit = leases.GroupBy(l => l.UnitId).ToDictionary(g => g.Key, g => g.First());
            var balances = await _boma.Invoices.AsNoTracking()
                .Where(i => i.CompanyId == companyId && i.Status != InvoiceStatus.Void && unitIds.Contains(i.Lease.UnitId))
                .GroupBy(i => i.Lease.UnitId).Select(g => new { UnitId = g.Key, Balance = g.Sum(i => i.TotalAmount - i.AmountPaid) })
                .ToDictionaryAsync(x => x.UnitId, x => x.Balance, ct);
            var rows = units.Select(u =>
            {
                leaseByUnit.TryGetValue(u.Id, out var lease);
                return new RentRollRow(u.Property.Name, u.UnitNumber, u.UnitType.Name,
                    lease != null ? "Occupied" : u.Status.ToString(), lease?.Tenant.Name, lease?.Tenant.Phone,
                    u.MonthlyRentOverride ?? u.UnitType.DefaultRent, lease?.EndDate, balances.GetValueOrDefault(u.Id));
            }).ToList();
            return new RentRollViewModel { Rows = rows, Properties = await ActiveProperties(companyId, ct), PropertyId = propertyId };
        }

        private async Task<OccupancyViewModel> BuildOccupancy(int companyId, int? propertyId, CancellationToken ct)
        {
            var properties = await _boma.Properties.AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive && (propertyId == null || p.Id == propertyId))
                .Include(p => p.Units).OrderBy(p => p.Name).ToListAsync(ct);
            var activeUnitIds = await _boma.Leases.AsNoTracking()
                .Where(l => l.IsActive && l.Unit.Property.CompanyId == companyId)
                .Select(l => l.UnitId).Distinct().ToListAsync(ct);
            var active = activeUnitIds.ToHashSet();
            var rows = properties.Select(p =>
            {
                var occupied = p.Units.Count(u => active.Contains(u.Id));
                var vacant = p.Units.Count(u => !active.Contains(u.Id) && u.Status == UnitStatus.Vacant);
                var maintenance = p.Units.Count(u => !active.Contains(u.Id) && u.Status == UnitStatus.UnderMaintenance);
                return new OccupancyRow(p.Name, p.Units.Count, occupied, vacant, maintenance);
            }).ToList();
            return new OccupancyViewModel { Rows = rows, Properties = await ActiveProperties(companyId, ct), PropertyId = propertyId };
        }

        private async Task<WaterUsageViewModel> BuildWaterUsage(int companyId, int? propertyId, DateTime? fromMonth, DateTime? toMonth, CancellationToken ct)
        {
            var query = _boma.WaterMeterReadings.AsNoTracking()
                .Include(r => r.Unit).ThenInclude(u => u.Property)
                .Include(r => r.Unit).ThenInclude(u => u.UnitType)
                .Include(r => r.Invoice)
                .Where(r => r.Unit.Property.CompanyId == companyId);
            if (propertyId != null) query = query.Where(r => r.Unit.PropertyId == propertyId);
            if (fromMonth != null)
            {
                var from = new DateTime(fromMonth.Value.Year, fromMonth.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                query = query.Where(r => (r.MonthStart ?? r.ReadingDate) >= from);
            }
            if (toMonth != null)
            {
                var to = new DateTime(toMonth.Value.Year, toMonth.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
                query = query.Where(r => (r.MonthStart ?? r.ReadingDate) < to);
            }
            var readings = await query.OrderByDescending(r => r.MonthStart ?? r.ReadingDate)
                .ThenBy(r => r.Unit.Property.Name).ThenBy(r => r.Unit.UnitNumber).ToListAsync(ct);
            return new WaterUsageViewModel
            {
                Rows = readings.Select(r => new WaterUsageRow(r.Unit.Property.Name, r.Unit.UnitNumber,
                    r.Unit.UnitType.Name, r.MonthStart ?? new DateTime(r.ReadingDate.Year, r.ReadingDate.Month, 1),
                    r.ReadingDate, r.PreviousReading, r.CurrentReading, r.UnitsConsumed,
                    r.IsEstimated, r.MeterReset, r.Invoice?.InvoiceNumber)).ToList(),
                Properties = await ActiveProperties(companyId, ct), PropertyId = propertyId,
                FromMonth = fromMonth, ToMonth = toMonth
            };
        }

        private async Task<TenantStatementViewModel> BuildTenantStatement(int companyId, int? tenantId, CancellationToken ct)
        {
            var tenants = await _boma.Tenants.AsNoTracking().Where(t => t.CompanyId == companyId)
                .OrderBy(t => t.Name).ToListAsync(ct);
            var vm = new TenantStatementViewModel { Tenants = tenants, TenantId = tenantId };
            if (tenantId == null || !tenants.Any(t => t.Id == tenantId)) return vm;
            var leaseIds = await _boma.Leases.AsNoTracking()
                .Where(l => l.TenantId == tenantId && l.Unit.Property.CompanyId == companyId)
                .Select(l => l.Id).ToListAsync(ct);
            var invoices = await _boma.Invoices.AsNoTracking().Where(i => i.CompanyId == companyId && leaseIds.Contains(i.LeaseId))
                .OrderBy(i => i.IssuedDate).ToListAsync(ct);
            var payments = await _boma.Payments.AsNoTracking().Where(p => p.CompanyId == companyId && p.LeaseId != null && leaseIds.Contains(p.LeaseId.Value))
                .OrderBy(p => p.ReceivedDate).ToListAsync(ct);
            var events = new List<TenantStatementRow>();
            events.AddRange(invoices.Select(i => new TenantStatementRow(i.IssuedDate, "Invoice", i.InvoiceNumber,
                $"Invoice for {i.PeriodStart:MMMM yyyy} ({i.Status})", i.Status == InvoiceStatus.Void ? 0 : i.TotalAmount, 0m, 0m)));
            events.AddRange(payments.Select(p => new TenantStatementRow(p.ReceivedDate,
                p.Status == PaymentStatus.Posted ? "Payment" : "Reversal", p.ReceiptNumber,
                p.Status == PaymentStatus.Posted ? $"{p.Method} payment" : $"Reversed: {p.ReversalReason}",
                p.Status == PaymentStatus.Reversed ? p.Amount : 0m,
                p.Status == PaymentStatus.Posted ? p.Amount : 0m, 0m)));
            decimal balance = 0;
            foreach (var row in events.OrderBy(r => r.Date).ThenBy(r => r.Type == "Invoice" ? 0 : 1).ThenBy(r => r.Reference))
            {
                balance += row.Debit - row.Credit;
                row.Balance = balance;
                vm.Rows.Add(row);
            }
            vm.TenantName = tenants.First(t => t.Id == tenantId).Name;
            vm.ClosingBalance = balance;
            return vm;
        }

        [HttpGet]
        public async Task<IActionResult> Arrears(int? propertyId, string? q, bool overdueOnly = false, CancellationToken ct = default)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var report = await _reports.GetArrearsAsync(companyId.Value, propertyId, q, overdueOnly, ct);

            var properties = await _boma.Properties.AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .OrderBy(p => p.Name)
                .ToListAsync(ct);

            return View(new ArrearsViewModel
            {
                Report = report,
                Properties = properties,
                PropertyId = propertyId,
                Q = q,
                OverdueOnly = overdueOnly
            });
        }

        // The same report, for Excel. It uses the same filters as the page.
        [HttpGet]
        public async Task<IActionResult> ArrearsCsv(int? propertyId, string? q, bool overdueOnly = false, CancellationToken ct = default)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var report = await _reports.GetArrearsAsync(companyId.Value, propertyId, q, overdueOnly, ct);
            var ci = CultureInfo.InvariantCulture;

            var csv = new StringBuilder();
            csv.AppendLine("Tenant,Phone,Property,Unit,Current,1-30 days,31-60 days,61-90 days,Over 90 days,Total,Credit held,Oldest due date,Days overdue");

            foreach (var r in report.Rows)
            {
                csv.AppendLine(string.Join(",",
                    Text(r.TenantName),
                    Text(r.TenantPhone),
                    Text(r.PropertyName),
                    Text(r.UnitNumber),
                    r.Current.ToString("0.00", ci),
                    r.Days1To30.ToString("0.00", ci),
                    r.Days31To60.ToString("0.00", ci),
                    r.Days61To90.ToString("0.00", ci),
                    r.Over90.ToString("0.00", ci),
                    r.Total.ToString("0.00", ci),
                    r.Credit.ToString("0.00", ci),
                    r.OldestDueDate.ToString("yyyy-MM-dd", ci),
                    r.MaxDaysOverdue.ToString(ci)));
            }

            csv.AppendLine(string.Join(",",
                "Total", "", "", "",
                report.TotalCurrent.ToString("0.00", ci),
                report.Total1To30.ToString("0.00", ci),
                report.Total31To60.ToString("0.00", ci),
                report.Total61To90.ToString("0.00", ci),
                report.TotalOver90.ToString("0.00", ci),
                report.Total.ToString("0.00", ci),
                report.TotalCredit.ToString("0.00", ci),
                "", ""));

            // A byte-order mark makes Excel read the file as UTF-8.
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();

            return File(bytes, "text/csv; charset=utf-8", $"arrears-{report.AsOf:yyyy-MM-dd}.csv");
        }

        // One text cell for a CSV file. A cell starting with = + - or @ would be run as a
        // formula by Excel, so it is made safe, and quotes and commas are escaped.
        private static string Text(string? value)
        {
            if (string.IsNullOrEmpty(value)) return "";

            var text = value.Replace("\r", " ").Replace("\n", " ");
            if ("=+-@".IndexOf(text[0]) >= 0) text = "'" + text;

            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }
    }

    public class ArrearsViewModel
    {
        public ArrearsReport Report { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public int? PropertyId { get; set; }
        public string? Q { get; set; }
        public bool OverdueOnly { get; set; }

        public bool IsFiltered => PropertyId != null || !string.IsNullOrWhiteSpace(Q) || OverdueOnly;
    }

    public record CollectionReportRow(DateTime Day, PaymentMethod Method, string Property, int Count, decimal Total);
    public class CollectionsReportViewModel
    {
        public List<CollectionReportRow> Rows { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public int? PropertyId { get; set; }
        public decimal Total => Rows.Sum(r => r.Total);
    }

    public record RentRollRow(string Property, string Unit, string UnitType, string Occupancy,
        string? Tenant, string? Phone, decimal Rent, DateTime? LeaseEnd, decimal Balance);
    public class RentRollViewModel
    {
        public List<RentRollRow> Rows { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public int? PropertyId { get; set; }
    }

    public record OccupancyRow(string Property, int Total, int Occupied, int Vacant, int Maintenance)
    {
        public decimal OccupancyRate => Total == 0 ? 0 : Math.Round(Occupied * 100m / Total, 1);
    }
    public class OccupancyViewModel
    {
        public List<OccupancyRow> Rows { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public int? PropertyId { get; set; }
    }

    public record WaterUsageRow(string Property, string Unit, string UnitType, DateTime Month,
        DateTime ReadDate, decimal Previous, decimal Current, decimal Used, bool Estimated,
        bool MeterReset, string? Invoice);
    public class WaterUsageViewModel
    {
        public List<WaterUsageRow> Rows { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public int? PropertyId { get; set; }
        public DateTime? FromMonth { get; set; }
        public DateTime? ToMonth { get; set; }
        public decimal TotalUsage => Rows.Sum(r => r.Used);
    }

    public class TenantStatementRow
    {
        public TenantStatementRow(DateTime date, string type, string reference, string description,
            decimal debit, decimal credit, decimal balance)
        {
            Date = date;
            Type = type;
            Reference = reference;
            Description = description;
            Debit = debit;
            Credit = credit;
            Balance = balance;
        }
        public DateTime Date { get; }
        public string Type { get; }
        public string Reference { get; }
        public string Description { get; }
        public decimal Debit { get; }
        public decimal Credit { get; }
        public decimal Balance { get; set; }
    }
    public class TenantStatementViewModel
    {
        public List<BomaTenant> Tenants { get; set; } = new();
        public List<TenantStatementRow> Rows { get; set; } = new();
        public int? TenantId { get; set; }
        public string? TenantName { get; set; }
        public decimal ClosingBalance { get; set; }
    }
}

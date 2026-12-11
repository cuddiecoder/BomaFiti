using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using Trustline.Boma.Services;
using BomaFiti.Services;
using BomaFiti.Services.Boma;
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:properties")]
    public class PropertiesController : Controller
    {
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly IInvoiceGenerator _invoiceGenerator;

        public PropertiesController(BomaDbContext boma, ICurrentCompanyContext companyContext, IInvoiceGenerator invoiceGenerator)
        {
            _boma = boma;
            _companyContext = companyContext;
            _invoiceGenerator = invoiceGenerator;
        }

        [HttpGet]
        public async Task<IActionResult> IssueInvoices(int id, DateTime? month, DateTime? waterMonth, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var property = await _boma.Properties.Include(p => p.Units)
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId, ct);
            if (property == null) return NotFound();
            var period = InvoiceGenerator.FirstOfMonth(month ?? DateTime.UtcNow);
            var leases = await _boma.Leases.Include(l => l.Tenant).Include(l => l.Unit)
                .Where(l => l.IsActive && l.Unit.PropertyId == id).OrderBy(l => l.Unit.UnitNumber).ToListAsync(ct);
            var invoiceUnitIds = await _boma.Invoices.Where(i => i.CompanyId == companyId && i.PeriodStart == period && i.Status != InvoiceStatus.Void)
                .Select(i => i.Lease.UnitId).ToListAsync(ct);
            var readingMonth = InvoiceGenerator.FirstOfMonth(waterMonth ?? period.AddMonths(-1));
            var readingUnitIds = await _boma.WaterMeterReadings.Where(r => r.Unit.PropertyId == id &&
                    (r.MonthStart == readingMonth || (r.MonthStart == null && r.ReadingDate >= readingMonth && r.ReadingDate < readingMonth.AddMonths(1))))
                .Select(r => r.UnitId).ToListAsync(ct);
            var historyUnitIds = await _boma.WaterMeterReadings.Where(r => r.Unit.PropertyId == id && r.UnitsConsumed > 0 &&
                    (r.MonthStart == null ? r.ReadingDate < readingMonth : r.MonthStart < readingMonth))
                .Select(r => r.UnitId).Distinct().ToListAsync(ct);
            ViewBag.EstimatedUnitIds = leases.Where(l => !invoiceUnitIds.Contains(l.UnitId) && !readingUnitIds.Contains(l.UnitId) && historyUnitIds.Contains(l.UnitId)).Select(l => l.UnitId).ToHashSet();
            ViewBag.Property = property;
            ViewBag.Month = period;
            ViewBag.WaterMonth = readingMonth;
            ViewBag.Ready = leases.Count(l => !invoiceUnitIds.Contains(l.UnitId) && readingUnitIds.Contains(l.UnitId));
            ViewBag.Estimated = leases.Count(l => !invoiceUnitIds.Contains(l.UnitId) && !readingUnitIds.Contains(l.UnitId) && historyUnitIds.Contains(l.UnitId));
            ViewBag.Already = invoiceUnitIds.Count;
            ViewBag.Blocked = leases.Count(l => !invoiceUnitIds.Contains(l.UnitId) && !readingUnitIds.Contains(l.UnitId) && !historyUnitIds.Contains(l.UnitId));
            ViewBag.Vacant = property.Units.Count(u => u.Status == UnitStatus.Vacant);
            ViewBag.Leases = leases;
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> IssueAll(int id, DateTime month, DateTime? waterMonth, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var owned = await _boma.Properties.AnyAsync(p => p.Id == id && p.CompanyId == companyId, ct);
            if (!owned) return NotFound();
            var period = InvoiceGenerator.FirstOfMonth(month);
            var selectedWaterMonth = InvoiceGenerator.FirstOfMonth(waterMonth ?? period.AddMonths(-1));
            var leaseIds = await _boma.Leases.Where(l => l.IsActive && l.Unit.PropertyId == id && l.Unit.Property.CompanyId == companyId)
                .Select(l => l.Id).ToListAsync(ct);
            var created = 0;
            foreach (var leaseId in leaseIds)
            {
                var result = await _invoiceGenerator.GenerateForLeaseAsync(companyId.Value, leaseId, period,
                    User.FindFirstValue(ClaimTypes.NameIdentifier), ct, selectedWaterMonth);
                if (result.Status == InvoiceBuildStatus.Created) created++;
            }
            TempData["StatusMessage"] = $"Issued {created} invoice(s) for {period:MMMM yyyy}.";
            return RedirectToAction(nameof(IssueInvoices), new { id, month = period, waterMonth = selectedWaterMonth });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> IssueUnitInvoice(int id, int leaseId, DateTime month, DateTime? waterMonth, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var leaseOwned = await _boma.Leases.AnyAsync(l => l.Id == leaseId && l.IsActive && l.Unit.PropertyId == id && l.Unit.Property.CompanyId == companyId, ct);
            if (!leaseOwned) return NotFound();
            var period = InvoiceGenerator.FirstOfMonth(month);
            var selectedWaterMonth = InvoiceGenerator.FirstOfMonth(waterMonth ?? period.AddMonths(-1));
            var result = await _invoiceGenerator.GenerateForLeaseAsync(companyId.Value, leaseId, period,
                User.FindFirstValue(ClaimTypes.NameIdentifier), ct, selectedWaterMonth);
            TempData["StatusMessage"] = result.Message;
            return RedirectToAction(nameof(IssueInvoices), new { id, month = period, waterMonth = selectedWaterMonth });
        }

        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var properties = await _boma.Properties
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .Include(p => p.Units)
                .OrderBy(p => p.Name)
                .ToListAsync();

            return View(properties);
        }

        [HttpGet]
        public async Task<IActionResult> ExportCsv(CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var rows = await _boma.Properties.AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .Include(p => p.Units)
                .OrderBy(p => p.Name)
                .ToListAsync(ct);
            var bytes = BomaExcelCsv.Create(
                new[] { "Property", "Address", "County", "Town", "Help phone", "Payment instructions", "Units", "Occupied", "Vacant", "Added by" },
                rows.Select(p => new object?[] { p.Name, p.Address, p.County, p.Town, p.HelpPhone, p.PaymentInstructions,
                    p.Units.Count, p.Units.Count(u => u.Status == UnitStatus.Occupied), p.Units.Count(u => u.Status == UnitStatus.Vacant), p.CreatedByName ?? "Historical record" }));
            return File(bytes, "text/csv; charset=utf-8", $"properties-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        [HttpGet]
        public IActionResult Create()
        {
            return View(new Property());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Property model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            if (!string.IsNullOrWhiteSpace(model.County))
            {
                var county = KenyaCounties.Canonical(model.County);
                if (county == null) ModelState.AddModelError(nameof(model.County), "Choose a county from the list.");
                else model.County = county;
            }

            if (!ModelState.IsValid) return View(model);

            model.CompanyId = companyId.Value;
            model.CreatedAtUtc = DateTime.UtcNow;
            model.CreatedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            model.CreatedByName = User.FindFirstValue(ClaimTypes.GivenName) ?? User.Identity?.Name;
            model.MpesaPaybill = string.IsNullOrWhiteSpace(model.MpesaPaybill)
                ? null
                : new string(model.MpesaPaybill.Where(char.IsAsciiDigit).ToArray());
            _boma.Properties.Add(model);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Created '{model.Name}'.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var property = await _boma.Properties
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId);

            if (property == null) return NotFound();

            return View(property);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(Property model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var property = await _boma.Properties
                .FirstOrDefaultAsync(p => p.Id == model.Id && p.CompanyId == companyId);

            if (property == null) return NotFound();
            if (!string.IsNullOrWhiteSpace(model.County))
            {
                var county = KenyaCounties.Canonical(model.County);
                if (county == null) ModelState.AddModelError(nameof(model.County), "Choose a county from the list.");
                else model.County = county;
            }

            if (!ModelState.IsValid) return View(model);

            property.Name = model.Name;
            property.Address = model.Address;
            property.County = model.County;
            property.Town = model.Town;
            property.HelpPhone = model.HelpPhone;
            property.PaymentInstructions = model.PaymentInstructions;
            property.MpesaPaybill = string.IsNullOrWhiteSpace(model.MpesaPaybill)
                ? null
                : new string(model.MpesaPaybill.Where(char.IsAsciiDigit).ToArray());

            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Updated '{property.Name}'.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var property = await _boma.Properties
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId);

            if (property == null) return NotFound();

            // Soft delete — properties with historical units/leases shouldn't
            // vanish from the database, only stop appearing in the active list.
            property.IsActive = false;
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Removed '{property.Name}'.";
            return RedirectToAction(nameof(Index));
        }
    }
}

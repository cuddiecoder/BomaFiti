using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Services;
using BomaFiti.Services;
using BomaFiti.Services.Boma;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:invoices")]
    public class InvoicesController : Controller
    {
        private readonly IInvoiceGenerator _generator;
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly ILogger<InvoicesController> _logger;
        private readonly IBomaInvoiceNotifier _notifier;

        public InvoicesController(
            IInvoiceGenerator generator,
            BomaDbContext boma,
            ICurrentCompanyContext companyContext,
            ILogger<InvoicesController> logger,
            IBomaInvoiceNotifier notifier)
        {
            _generator = generator;
            _boma = boma;
            _companyContext = companyContext;
            _logger = logger;
            _notifier = notifier;
        }

        [HttpGet]
        public async Task<IActionResult> Index(DateTime? month, int? propertyId, int? unitTypeId, string? status, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var query = _boma.Invoices
                .AsNoTracking()
                .Include(i => i.Lease).ThenInclude(l => l.Tenant)
                .Include(i => i.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .Include(i => i.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.UnitType)
                .Where(i => i.CompanyId == companyId);
            if (month != null) { var start = new DateTime(month.Value.Year, month.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc); query = query.Where(i => i.PeriodStart == start); }
            if (propertyId != null) query = query.Where(i => i.Lease.Unit.PropertyId == propertyId);
            if (unitTypeId != null) query = query.Where(i => i.Lease.Unit.UnitTypeId == unitTypeId);
            if (string.Equals(status, "paid", StringComparison.OrdinalIgnoreCase)) query = query.Where(i => i.Status == Trustline.Boma.Models.InvoiceStatus.Paid);
            if (string.Equals(status, "partial", StringComparison.OrdinalIgnoreCase)) query = query.Where(i => i.Status == Trustline.Boma.Models.InvoiceStatus.PartiallyPaid);
            if (string.Equals(status, "unpaid", StringComparison.OrdinalIgnoreCase)) query = query.Where(i => i.Status == Trustline.Boma.Models.InvoiceStatus.Issued);
            if (string.Equals(status, "overdue", StringComparison.OrdinalIgnoreCase)) query = query.Where(i => i.Status != Trustline.Boma.Models.InvoiceStatus.Void && i.TotalAmount > i.AmountPaid && i.DueDate < DateTime.UtcNow.Date);
            ViewBag.Properties = await _boma.Properties.Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.Name).ToListAsync(ct);
            ViewBag.UnitTypes = await _boma.UnitTypes.Where(t => t.CompanyId == companyId && (propertyId == null || _boma.Units.Any(u => u.UnitTypeId == t.Id && u.PropertyId == propertyId))).OrderBy(t => t.Name).ToListAsync(ct);
            ViewBag.Month = month; ViewBag.PropertyId = propertyId; ViewBag.UnitTypeId = unitTypeId; ViewBag.Status = status;
            var invoices = await query
                .OrderByDescending(i => i.IssuedDate)
                .ThenByDescending(i => i.Id)
                .Take(200)
                .ToListAsync(ct);

            return View(invoices);
        }

        [HttpGet]
        public async Task<IActionResult> ExportCsv(DateTime? month, int? propertyId, int? unitTypeId, string? status, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var query = _boma.Invoices.AsNoTracking()
                .Include(i => i.Lease).ThenInclude(l => l.Tenant)
                .Include(i => i.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .Include(i => i.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.UnitType)
                .Where(i => i.CompanyId == companyId);
            if (month != null)
            {
                var start = new DateTime(month.Value.Year, month.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                query = query.Where(i => i.PeriodStart == start);
            }
            if (propertyId != null) query = query.Where(i => i.Lease.Unit.PropertyId == propertyId);
            if (unitTypeId != null) query = query.Where(i => i.Lease.Unit.UnitTypeId == unitTypeId);
            if (string.Equals(status, "paid", StringComparison.OrdinalIgnoreCase)) query = query.Where(i => i.Status == Trustline.Boma.Models.InvoiceStatus.Paid);
            if (string.Equals(status, "partial", StringComparison.OrdinalIgnoreCase)) query = query.Where(i => i.Status == Trustline.Boma.Models.InvoiceStatus.PartiallyPaid);
            if (string.Equals(status, "unpaid", StringComparison.OrdinalIgnoreCase)) query = query.Where(i => i.Status == Trustline.Boma.Models.InvoiceStatus.Issued);
            if (string.Equals(status, "overdue", StringComparison.OrdinalIgnoreCase)) query = query.Where(i => i.Status != Trustline.Boma.Models.InvoiceStatus.Void && i.TotalAmount > i.AmountPaid && i.DueDate < DateTime.UtcNow.Date);
            var invoices = await query.OrderByDescending(i => i.PeriodStart).ThenBy(i => i.InvoiceNumber).ToListAsync(ct);
            var bytes = BomaExcelCsv.Create(
                new[] { "Invoice", "Tenant", "Phone", "Property", "Unit", "House type", "Period", "Issued", "Due", "Rent", "Other charges", "Water", "Total", "Paid", "Balance", "Status", "Water estimated" },
                invoices.Select(i => new object?[] { i.InvoiceNumber, i.Lease.Tenant.Name, i.Lease.Tenant.Phone,
                    i.Lease.Unit.Property.Name, i.Lease.Unit.UnitNumber, i.Lease.Unit.UnitType.Name,
                    i.PeriodStart.ToString("yyyy-MM"), i.IssuedDate, i.DueDate, i.RentAmount, i.ChargesAmount,
                    i.WaterAmount, i.TotalAmount, i.AmountPaid, i.BalanceDue, i.Status.ToString(), i.WaterEstimated }));
            return File(bytes, "text/csv; charset=utf-8", $"invoices-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResendSelected(
            List<int>? selectedInvoiceIds, bool sendSms, bool sendEmail,
            DateTime? month, int? propertyId, int? unitTypeId, string? status,
            CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            IActionResult BackToList() => RedirectToAction(nameof(Index), new { month, propertyId, unitTypeId, status });
            if (!sendSms && !sendEmail)
            {
                TempData["ErrorMessage"] = "Choose SMS, email, or both before resending.";
                return BackToList();
            }

            var requestedIds = (selectedInvoiceIds ?? new List<int>()).Where(id => id > 0).Distinct().ToList();
            if (requestedIds.Count == 0)
            {
                TempData["ErrorMessage"] = "Select at least one invoice to resend.";
                return BackToList();
            }

            // Never trust posted invoice IDs: resolve every selection inside this customer's data.
            var eligibleIds = await _boma.Invoices.AsNoTracking()
                .Where(i => requestedIds.Contains(i.Id) && i.CompanyId == companyId)
                .Select(i => i.Id)
                .ToListAsync(ct);

            var sent = 0;
            var failed = 0;
            var skipped = requestedIds.Count - eligibleIds.Count;
            foreach (var id in eligibleIds)
            {
                var result = await _notifier.ResendChannelsAsync(companyId.Value, id, sendSms, sendEmail, ct);
                sent += result.Sent;
                failed += result.Failed;
                skipped += result.Skipped;
            }

            TempData[sent > 0 && failed == 0 ? "StatusMessage" : "ErrorMessage"] =
                $"Selected invoice notices: {sent} sent; {failed} failed; {skipped} skipped.";
            return BackToList();
        }

        // Bills one lease for the current month, from the lease page.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GenerateForLease(int leaseId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            InvoiceBuildResult result;

            try
            {
                result = await _generator.GenerateForLeaseAsync(
                    companyId.Value, leaseId, DateTime.UtcNow,
                    User.FindFirstValue(ClaimTypes.NameIdentifier), ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Invoice generation failed for lease {LeaseId}.", leaseId);
                result = new InvoiceBuildResult(leaseId, "", InvoiceBuildStatus.Failed,
                    "Something went wrong while generating the invoice. Nothing was saved.");
            }

            TempData["StatusMessage"] = result.Status == InvoiceBuildStatus.Created
                ? $"Invoice created. {result.Message}"
                : result.Message;

            return RedirectToAction("Detail", "Leases", new { id = leaseId });
        }
    }
}

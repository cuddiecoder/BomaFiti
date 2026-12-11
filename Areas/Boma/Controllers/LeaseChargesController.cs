using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Globalization;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using BomaFiti.Services;
using BomaFiti.Services.Boma;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:lease-charges")]
    public class LeaseChargesController : Controller
    {
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly IBomaInvoiceNotifier _invoiceNotifier;

        public LeaseChargesController(BomaDbContext boma, ICurrentCompanyContext companyContext,
            IBomaInvoiceNotifier invoiceNotifier)
        {
            _boma = boma;
            _companyContext = companyContext;
            _invoiceNotifier = invoiceNotifier;
        }

        private async Task<Lease?> LoadOwnedLeaseAsync(int leaseId, int companyId) =>
            await _boma.Leases
                .Include(l => l.Tenant)
                .Include(l => l.Unit).ThenInclude(u => u.Property)
                .FirstOrDefaultAsync(l => l.Id == leaseId && l.Unit.Property.CompanyId == companyId);

        private async Task LoadChargeTypesAsync(int companyId, bool optionalOnly = false)
        {
            var query = _boma.ChargeTypes.Where(t => t.CompanyId == companyId);
            if (optionalOnly) query = query.Where(t => !t.IsMandatory);
            ViewBag.ChargeTypes = await query
                .OrderBy(t => t.Name)
                .ToListAsync();
        }

        private async Task LoadInvoiceOptionsAsync(int leaseId)
        {
            ViewBag.Invoices = await _boma.Invoices.AsNoTracking()
                .Where(i => i.LeaseId == leaseId && i.Status != InvoiceStatus.Void)
                .OrderByDescending(i => i.PeriodStart)
                .Select(i => new LeaseInvoiceOption(i.Id, i.InvoiceNumber, i.PeriodStart, i.Status, i.TotalAmount - i.AmountPaid))
                .ToListAsync();
        }

        // ==================== LIST ====================

        public async Task<IActionResult> Index(LeaseChargeStatus? status, int? propertyId, int? unitTypeId, string? month)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var query = _boma.LeaseCharges
                .Include(c => c.Lease).ThenInclude(l => l.Tenant)
                .Include(c => c.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .Where(c => c.Lease.Unit.Property.CompanyId == companyId);

            if (status != null) query = query.Where(c => c.Status == status);
            if (propertyId != null) query = query.Where(c => c.Lease.Unit.PropertyId == propertyId);
            if (unitTypeId != null) query = query.Where(c => c.Lease.Unit.UnitTypeId == unitTypeId);
            if (DateTime.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var monthStart))
            {
                var start = new DateTime(monthStart.Year, monthStart.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                var end = start.AddMonths(1);
                query = query.Where(c => c.ChargeDate >= start && c.ChargeDate < end);
                ViewBag.Month = start.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            }
            else
            {
                ViewBag.Month = string.Empty;
            }

            // Pending first (enum value 0), newest first within each status.
            var charges = await query
                .OrderBy(c => c.Status).ThenByDescending(c => c.ChargeDate)
                .Take(200)
                .ToListAsync();

            ViewBag.Properties = await _boma.Properties.Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.Name).ToListAsync();
            ViewBag.UnitTypes = await _boma.UnitTypes.Where(t => t.CompanyId == companyId && (propertyId == null || _boma.Units.Any(u => u.UnitTypeId == t.Id && u.PropertyId == propertyId))).OrderBy(t => t.Name).ToListAsync();

            return View(charges);
        }

        [HttpGet]
        public async Task<IActionResult> ExportCsv(LeaseChargeStatus? status, int? propertyId, int? unitTypeId, string? month)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var query = _boma.LeaseCharges.AsNoTracking()
                .Include(c => c.Lease).ThenInclude(l => l.Tenant)
                .Include(c => c.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .Include(c => c.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.UnitType)
                .Where(c => c.Lease.Unit.Property.CompanyId == companyId);
            if (status != null) query = query.Where(c => c.Status == status);
            if (propertyId != null) query = query.Where(c => c.Lease.Unit.PropertyId == propertyId);
            if (unitTypeId != null) query = query.Where(c => c.Lease.Unit.UnitTypeId == unitTypeId);
            if (DateTime.TryParseExact(month, "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var monthStart))
            {
                var start = new DateTime(monthStart.Year, monthStart.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                query = query.Where(c => c.ChargeDate >= start && c.ChargeDate < start.AddMonths(1));
            }
            var charges = await query.OrderByDescending(c => c.ChargeDate).ThenBy(c => c.Id).ToListAsync();
            var bytes = BomaExcelCsv.Create(
                new[] { "Charge date", "Tenant", "Property", "Unit", "House type", "Description", "Amount", "Status" },
                charges.Select(c => new object?[] { c.ChargeDate, c.Lease.Tenant.Name,
                    c.Lease.Unit.Property.Name, c.Lease.Unit.UnitNumber, c.Lease.Unit.UnitType.Name,
                    c.Description, c.Amount, c.Status.ToString() }));
            return File(bytes, "text/csv; charset=utf-8", $"lease-charges-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        // ==================== ADD TO ONE LEASE ====================

        [HttpGet]
        public async Task<IActionResult> Create(int leaseId, int? invoiceId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var lease = await LoadOwnedLeaseAsync(leaseId, companyId.Value);
            if (lease == null) return NotFound();

            ViewBag.Lease = lease;
            await LoadChargeTypesAsync(companyId.Value, optionalOnly: true);
            await LoadInvoiceOptionsAsync(leaseId);

            if (invoiceId.HasValue && !await _boma.Invoices.AnyAsync(i => i.Id == invoiceId
                    && i.LeaseId == leaseId && i.CompanyId == companyId && i.Status != InvoiceStatus.Void))
                return NotFound();

            return View(new LeaseCharge { LeaseId = leaseId, InvoiceId = invoiceId, ChargeDate = DateTime.UtcNow.Date });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
            [Bind("LeaseId,InvoiceId,ChargeTypeId,Description,Amount,ChargeDate")] LeaseCharge model,
            CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            ModelState.Remove(nameof(LeaseCharge.Lease));
            ModelState.Remove(nameof(LeaseCharge.ChargeType));

            var lease = await LoadOwnedLeaseAsync(model.LeaseId, companyId.Value);
            if (lease == null) return NotFound();

            if (model.Amount == 0)
            {
                ModelState.AddModelError(nameof(model.Amount),
                    "Amount cannot be zero. Use a negative amount for a credit or discount.");
            }

            if (model.ChargeTypeId != null)
            {
                var chargeType = await _boma.ChargeTypes
                    .FirstOrDefaultAsync(t => t.Id == model.ChargeTypeId && t.CompanyId == companyId, ct);
                if (chargeType == null)
                {
                    ModelState.AddModelError(nameof(model.ChargeTypeId), "Select a valid charge type.");
                }
                else if (chargeType.IsMandatory)
                {
                    ModelState.AddModelError(nameof(model.ChargeTypeId), "Mandatory charge types are assigned for recurring billing. Choose an optional type here.");
                }
            }

            Invoice? selectedInvoice = null;
            if (model.InvoiceId.HasValue)
            {
                selectedInvoice = await _boma.Invoices.Include(i => i.Lines)
                    .FirstOrDefaultAsync(i => i.Id == model.InvoiceId && i.LeaseId == lease.Id
                        && i.CompanyId == companyId && i.Status != InvoiceStatus.Void, ct);
                if (selectedInvoice == null)
                    ModelState.AddModelError(nameof(model.InvoiceId), "Select a valid, non-void invoice for this tenant.");
                else if (model.Amount <= 0)
                    ModelState.AddModelError(nameof(model.Amount), "An invoice charge must be greater than zero. Use a negative amount as a credit for the next invoice.");
            }

            if (!ModelState.IsValid)
            {
                ViewBag.Lease = lease;
                await LoadChargeTypesAsync(companyId.Value, optionalOnly: true);
                await LoadInvoiceOptionsAsync(lease.Id);
                return View(model);
            }

            model.ChargeDate = DateTime.SpecifyKind(model.ChargeDate, DateTimeKind.Utc);
            model.Status = selectedInvoice == null ? LeaseChargeStatus.Pending : LeaseChargeStatus.Invoiced;
            model.CreatedAtUtc = DateTime.UtcNow;
            model.CreatedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);

            if (selectedInvoice != null)
            {
                model.InvoiceId = selectedInvoice.Id;
                selectedInvoice.ChargesAmount += model.Amount;
                selectedInvoice.TotalAmount += model.Amount;
                selectedInvoice.Lines.Add(new InvoiceLine
                {
                    LineType = InvoiceLineType.ExtraCharge,
                    Description = model.Description.Trim(),
                    Quantity = 1,
                    UnitPrice = model.Amount,
                    Amount = model.Amount,
                    SortOrder = selectedInvoice.Lines.Count == 0 ? 0 : selectedInvoice.Lines.Max(l => l.SortOrder) + 1
                });
                selectedInvoice.Status = selectedInvoice.AmountPaid >= selectedInvoice.TotalAmount
                    ? InvoiceStatus.Paid
                    : selectedInvoice.AmountPaid > 0 ? InvoiceStatus.PartiallyPaid : InvoiceStatus.Issued;
            }

            _boma.LeaseCharges.Add(model);
            await _boma.SaveChangesAsync(ct);

            if (selectedInvoice != null)
            {
                TempData["StatusMessage"] = $"Charge added to {selectedInvoice.InvoiceNumber}: KSh {model.Amount:N2}. New balance: KSh {selectedInvoice.BalanceDue:N2}.";
                try
                {
                    var notice = await _invoiceNotifier.ResendAsync(companyId.Value, selectedInvoice.Id, ct);
                    TempData["StatusMessage"] += $" Updated invoice notice: {notice.Sent} sent, {notice.Failed} failed, {notice.Skipped} skipped.";
                }
                catch
                {
                    TempData["StatusMessage"] += " The charge was saved, but its updated invoice notice could not be sent; resend it from the invoice page.";
                }
                return RedirectToAction("Detail", "InvoiceDetail", new { id = selectedInvoice.Id });
            }

            TempData["StatusMessage"] = $"Charge added: {model.Description} - KSh {model.Amount:N2}. It will appear on the next invoice.";
            return RedirectToAction("Detail", "Leases", new { id = model.LeaseId });
        }

        // ==================== WAIVE ====================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Waive(int id, int? fromLeaseId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var charge = await _boma.LeaseCharges
                .Include(c => c.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .FirstOrDefaultAsync(c => c.Id == id && c.Lease.Unit.Property.CompanyId == companyId);

            if (charge == null) return NotFound();

            // Only a charge that hasn't been billed yet can be waived - once
            // it is on an invoice, it has to be corrected with a credit.
            if (charge.Status != LeaseChargeStatus.Pending)
            {
                TempData["StatusMessage"] = "Only pending charges can be waived. Add a negative charge to credit an invoiced one.";
            }
            else
            {
                charge.Status = LeaseChargeStatus.Waived;
                await _boma.SaveChangesAsync();
                TempData["StatusMessage"] = $"Waived: {charge.Description}.";
            }

            return fromLeaseId != null
                ? RedirectToAction("Detail", "Leases", new { id = fromLeaseId })
                : RedirectToAction(nameof(Index));
        }

        // ==================== BULK ADD TO A WHOLE PROPERTY ====================

        [HttpGet]
        public async Task<IActionResult> BulkAdd()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            ViewBag.Properties = await _boma.Properties
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .OrderBy(p => p.Name).ToListAsync();
            await LoadChargeTypesAsync(companyId.Value);

            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BulkAdd(
            int propertyId, string? description, decimal amount, DateTime chargeDate, int? chargeTypeId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var propertyOwned = await _boma.Properties
                .AnyAsync(p => p.Id == propertyId && p.CompanyId == companyId);
            if (!propertyOwned) return NotFound();

            string? error = null;
            if (string.IsNullOrWhiteSpace(description)) error = "A description is required.";
            else if (amount == 0) error = "Amount cannot be zero.";
            else if (chargeTypeId != null &&
                     !await _boma.ChargeTypes.AnyAsync(t => t.Id == chargeTypeId && t.CompanyId == companyId))
                error = "Select a valid charge type.";

            if (error != null)
            {
                TempData["StatusMessage"] = error;
                return RedirectToAction(nameof(BulkAdd));
            }

            var leaseIds = await _boma.Leases
                .Where(l => l.IsActive && l.Unit.PropertyId == propertyId)
                .Select(l => l.Id)
                .ToListAsync();

            if (leaseIds.Count == 0)
            {
                TempData["StatusMessage"] = "That property has no active leases, so nothing was added.";
                return RedirectToAction(nameof(BulkAdd));
            }

            var date = DateTime.SpecifyKind(chargeDate, DateTimeKind.Utc);
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

            foreach (var leaseId in leaseIds)
            {
                _boma.LeaseCharges.Add(new LeaseCharge
                {
                    LeaseId = leaseId,
                    ChargeTypeId = chargeTypeId,
                    Description = description!.Trim(),
                    Amount = amount,
                    ChargeDate = date,
                    Status = LeaseChargeStatus.Pending,
                    CreatedByUserId = userId
                });
            }

            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Added '{description!.Trim()}' (KSh {amount:N2}) to {leaseIds.Count} active lease(s).";
            return RedirectToAction(nameof(Index), new { status = LeaseChargeStatus.Pending });
        }
    }

    public record LeaseInvoiceOption(int Id, string InvoiceNumber, DateTime PeriodStart,
        InvoiceStatus Status, decimal BalanceDue);
}

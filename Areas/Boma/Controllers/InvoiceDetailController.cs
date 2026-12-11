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
using Trustline.Boma.Models;
using Trustline.Boma.Services;
using BomaFiti.Services;
using BomaFiti.Services.Boma;

namespace BomaFiti.Areas.Boma.Controllers
{
    /// <summary>
    /// The page for one invoice, and voiding it. It has its own attribute routes
    /// (/Boma/Invoices/Detail/5), so the invoice list controller is left alone.
    /// </summary>
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    public class InvoiceDetailController : Controller
    {
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly IInvoiceVoidService _voidService;
        private readonly ILogger<InvoiceDetailController> _logger;
        private readonly IBomaInvoiceNotifier _notifier;

        public InvoiceDetailController(
            BomaDbContext boma,
            ICurrentCompanyContext companyContext,
            IInvoiceVoidService voidService,
            IBomaInvoiceNotifier notifier,
            ILogger<InvoiceDetailController> logger)
        {
            _boma = boma;
            _companyContext = companyContext;
            _voidService = voidService;
            _notifier = notifier;
            _logger = logger;
        }

        [HttpGet("Boma/Invoices/Detail/{id:int}")]
        public async Task<IActionResult> Detail(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var invoice = await _boma.Invoices.AsNoTracking()
                .Include(i => i.Lines)
                .Include(i => i.Lease).ThenInclude(l => l.Tenant)
                .Include(i => i.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .Include(i => i.Lease).ThenInclude(l => l.Deposit)
                .Include(i => i.WaterBill).ThenInclude(b => b!.Allocations).ThenInclude(a => a.Payment)
                .FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == companyId);

            if (invoice == null) return NotFound();

            var allocations = await _boma.PaymentAllocations.AsNoTracking()
                .Include(a => a.Payment)
                .Where(a => a.InvoiceId == id)
                .OrderBy(a => a.Payment.ReceivedDate).ThenBy(a => a.Id)
                .ToListAsync();
            var settings = await _boma.CompanySettings.AsNoTracking()
                .FirstOrDefaultAsync(s => s.CompanyId == companyId);
            var optionalChargeTypes = await _boma.ChargeTypes.AsNoTracking()
                .Where(t => t.CompanyId == companyId && !t.IsMandatory)
                .OrderBy(t => t.Name)
                .Select(t => new OptionalInvoiceChargeOption { Id = t.Id, Name = t.Name })
                .ToListAsync();
            var property = invoice.Lease.Unit.Property;
            var helpPhone = BomaInvoicePresentation.HelpPhone(property, settings);
            var balanceForward = await BomaInvoicePresentation.BalanceForwardAsync(_boma, invoice);

            return View(new InvoiceDetailViewModel
            {
                Invoice = invoice,
                Allocations = allocations
                ,Settings = settings,
                BalanceForward = balanceForward,
                PaymentInstructions = BomaInvoicePresentation.PaymentInstructions(property, settings, invoice, helpPhone),
                HelpPhone = helpPhone,
                OptionalChargeTypes = optionalChargeTypes
            });
        }

        [HttpPost("Boma/Invoices/AddOptionalCharges/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddOptionalCharges(
            int id, List<OptionalInvoiceChargeInput> selections, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var invoice = await _boma.Invoices
                .Include(i => i.Lines)
                .Include(i => i.Lease)
                .FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == companyId, ct);
            if (invoice == null) return NotFound();
            if (invoice.Status == InvoiceStatus.Void)
            {
                TempData["ErrorMessage"] = "Optional charges cannot be added to a void invoice.";
                return RedirectToAction(nameof(Detail), new { id });
            }

            var selected = (selections ?? new List<OptionalInvoiceChargeInput>())
                .Where(s => s.Selected).ToList();
            if (selected.Count == 0 || selected.Count > 50
                || selected.Select(s => s.ChargeTypeId).Distinct().Count() != selected.Count
                || selected.Any(s => s.Amount <= 0))
            {
                TempData["ErrorMessage"] = "Select at least one charge, enter a positive amount for each, and submit no more than one of each charge type.";
                return RedirectToAction(nameof(Detail), new { id });
            }

            var typeIds = selected.Select(s => s.ChargeTypeId).ToList();
            var chargeTypes = await _boma.ChargeTypes
                .Where(t => t.CompanyId == companyId && !t.IsMandatory && typeIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, ct);
            if (chargeTypes.Count != typeIds.Count)
            {
                TempData["ErrorMessage"] = "One or more selected charge types are unavailable. Refresh the invoice and try again.";
                return RedirectToAction(nameof(Detail), new { id });
            }

            var alreadyAddedIds = await _boma.LeaseCharges
                .Where(c => c.InvoiceId == id && c.ChargeTypeId != null)
                .Select(c => c.ChargeTypeId!.Value)
                .ToListAsync(ct);
            if (typeIds.Intersect(alreadyAddedIds).Any())
            {
                TempData["ErrorMessage"] = "A selected charge type is already on this invoice.";
                return RedirectToAction(nameof(Detail), new { id });
            }

            var now = DateTime.UtcNow;
            var sortOrder = invoice.Lines.Count == 0 ? 0 : invoice.Lines.Max(l => l.SortOrder) + 1;
            foreach (var item in selected)
            {
                var type = chargeTypes[item.ChargeTypeId];
                var amount = decimal.Round(item.Amount, 2, MidpointRounding.AwayFromZero);
                invoice.Lines.Add(new InvoiceLine
                {
                    LineType = InvoiceLineType.ExtraCharge,
                    Description = type.Name,
                    Quantity = 1,
                    UnitPrice = amount,
                    Amount = amount,
                    SortOrder = sortOrder++
                });
                _boma.LeaseCharges.Add(new LeaseCharge
                {
                    LeaseId = invoice.LeaseId,
                    ChargeTypeId = type.Id,
                    Description = type.Name,
                    Amount = amount,
                    ChargeDate = now.Date,
                    Status = LeaseChargeStatus.Invoiced,
                    CreatedAtUtc = now,
                    CreatedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier),
                    InvoiceId = invoice.Id
                });
                invoice.ChargesAmount += amount;
                invoice.TotalAmount += amount;
            }

            invoice.Status = invoice.AmountPaid >= invoice.TotalAmount
                ? InvoiceStatus.Paid
                : invoice.AmountPaid > 0 ? InvoiceStatus.PartiallyPaid : InvoiceStatus.Issued;
            await _boma.SaveChangesAsync(ct);

            TempData["StatusMessage"] = $"Added {selected.Count} optional charge(s) to {invoice.InvoiceNumber}. New balance: KSh {invoice.BalanceDue:N2}.";
            try
            {
                var notice = await _notifier.ResendAsync(companyId.Value, invoice.Id, ct);
                TempData["StatusMessage"] += $" Updated invoice notice: {notice.Sent} sent, {notice.Failed} failed, {notice.Skipped} skipped.";
            }
            catch
            {
                TempData["StatusMessage"] += " The charges were saved, but the updated invoice notice could not be sent; resend it from this page.";
            }
            return RedirectToAction(nameof(Detail), new { id });
        }

        [HttpPost("Boma/Invoices/Resend/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Resend(int id, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            if (!await _boma.Invoices.AnyAsync(i => i.Id == id && i.CompanyId == companyId, ct)) return NotFound();
            var result = await _notifier.ResendAsync(companyId.Value, id, ct);
            var summary = $"Invoice notifications: {result.Sent} sent; {result.Failed} failed; {result.Skipped} skipped.";
            TempData[result.Sent > 0 && result.Failed == 0 ? "StatusMessage" : "ErrorMessage"] =
                string.IsNullOrWhiteSpace(result.Details) ? summary : $"{summary} {result.Details}";
            return RedirectToAction(nameof(Detail), new { id });
        }

        [HttpGet("Boma/Invoices/DownloadPdf/{id:int}")]
        public async Task<IActionResult> DownloadPdf(int id, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var invoice = await _boma.Invoices.AsNoTracking()
                .Include(i => i.Lines)
                .Include(i => i.Lease).ThenInclude(l => l.Tenant)
                .Include(i => i.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .Include(i => i.Lease).ThenInclude(l => l.Deposit)
                .FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == companyId, ct);
            if (invoice == null) return NotFound();
            var paid = await _boma.PaymentAllocations.AsNoTracking()
                .Where(a => a.InvoiceId == id && a.Invoice != null && a.Invoice.CompanyId == companyId && a.Payment.Status == PaymentStatus.Posted)
                .SumAsync(a => (decimal?)a.Amount, ct) ?? 0m;
            var settings = await _boma.CompanySettings.AsNoTracking()
                .FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);
            var balanceForward = await BomaInvoicePresentation.BalanceForwardAsync(_boma, invoice, ct);
            var pdf = BomaInvoicePdfGenerator.Generate(invoice, paid, settings, balanceForward);
            return File(pdf, "application/pdf", $"{invoice.InvoiceNumber}.pdf");
        }

        [HttpPost("Boma/Invoices/Void/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Void(int id, string? reason, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            InvoiceVoidResult result;

            try
            {
                result = await _voidService.VoidAsync(
                    companyId.Value, id, reason, User.FindFirstValue(ClaimTypes.NameIdentifier), ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Voiding invoice {InvoiceId} failed.", id);
                result = new InvoiceVoidResult(false, "Something went wrong, and nothing was changed. Please try again.");
            }

            if (result.Success) TempData["StatusMessage"] = result.Message;
            else TempData["ErrorMessage"] = result.Message;

            return RedirectToAction(nameof(Detail), new { id });
        }
    }

    public class InvoiceDetailViewModel
    {
        public Invoice Invoice { get; set; } = null!;
        public List<PaymentAllocation> Allocations { get; set; } = new();
        public BomaCompanySettings? Settings { get; set; }
        public BomaBalanceForward BalanceForward { get; set; } = new(0, 0);
        public string PaymentInstructions { get; set; } = string.Empty;
        public string HelpPhone { get; set; } = string.Empty;
        public List<OptionalInvoiceChargeOption> OptionalChargeTypes { get; set; } = new();
        public decimal TotalCurrentlyDue => BalanceForward.TotalDue(Invoice.BalanceDue + (Invoice.WaterBill?.BalanceDue ?? 0m));

        /// <summary>What the payments that are still posted add up to for this invoice.</summary>
        public decimal PostedPaid =>
            Allocations.Where(a => a.Payment.Status == PaymentStatus.Posted).Sum(a => a.Amount);

        public decimal WaterPaid
        {
            get
            {
                if (Invoice.WaterBill != null) return Invoice.WaterBill.Paid;
                var allocations = Allocations.Where(a => a.Payment.Status == PaymentStatus.Posted).ToList();
                var explicitWater = allocations.Where(a => a.Type == PaymentAllocationType.Water).Sum(a => a.Amount);
                var combined = allocations.Where(a => a.Type == PaymentAllocationType.Combined).Sum(a => a.Amount);
                return Math.Min(Invoice.WaterAmount, explicitWater + Math.Max(0, combined - Math.Max(0, Invoice.TotalAmount - Invoice.WaterAmount)));
            }
        }

        public decimal RentAndChargesPaid
        {
            get
            {
                var allocations = Allocations.Where(a => a.Payment.Status == PaymentStatus.Posted).ToList();
                var explicitRent = allocations.Where(a => a.Type == PaymentAllocationType.RentAndCharges).Sum(a => a.Amount);
                var combined = allocations.Where(a => a.Type == PaymentAllocationType.Combined).Sum(a => a.Amount);
                return Math.Min(Math.Max(0, Invoice.TotalAmount - Invoice.WaterAmount), explicitRent + Math.Max(0, combined - Invoice.WaterAmount));
            }
        }
    }

    public class OptionalInvoiceChargeOption
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    public class OptionalInvoiceChargeInput
    {
        public int ChargeTypeId { get; set; }
        public bool Selected { get; set; }
        public decimal Amount { get; set; }
    }
}

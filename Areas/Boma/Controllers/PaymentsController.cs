using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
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
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    public class PaymentsController : Controller
    {
        private const int PageSize = 50;

        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly IPaymentService _payments;
        private readonly IBomaPaymentReceiptNotifier _receipts;
        private readonly ILogger<PaymentsController> _logger;

        public PaymentsController(
            BomaDbContext boma,
            ICurrentCompanyContext companyContext,
            IPaymentService payments,
            IBomaPaymentReceiptNotifier receipts,
            ILogger<PaymentsController> logger)
        {
            _boma = boma;
            _companyContext = companyContext;
            _payments = payments;
            _receipts = receipts;
            _logger = logger;
        }

        // ==================== LIST ====================

        [HttpGet]
        public async Task<IActionResult> Index(
            string? q, PaymentMethod? method, PaymentStatus? status, DateTime? from, DateTime? to, int? propertyId, int? unitTypeId, int page = 1)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var query = _boma.Payments.AsNoTracking()
                .Include(p => p.Allocations)
                .Include(p => p.Lease).ThenInclude(l => l!.Tenant)
                .Include(p => p.Lease).ThenInclude(l => l!.Unit).ThenInclude(u => u.Property)
                .Where(p => p.CompanyId == companyId);

            if (!string.IsNullOrWhiteSpace(q))
            {
                var like = Like(q);
                query = query.Where(p =>
                    EF.Functions.ILike(p.ReceiptNumber, like)
                    || (p.ExternalReference != null && EF.Functions.ILike(p.ExternalReference, like))
                    || (p.PayerName != null && EF.Functions.ILike(p.PayerName, like))
                    || (p.PayerPhone != null && EF.Functions.ILike(p.PayerPhone, like))
                    || (p.Lease != null && (
                            EF.Functions.ILike(p.Lease.Tenant.Name, like)
                            || (p.Lease.Tenant.Phone != null && EF.Functions.ILike(p.Lease.Tenant.Phone, like))
                            || EF.Functions.ILike(p.Lease.Unit.UnitNumber, like))));
            }

            if (method != null) query = query.Where(p => p.Method == method);
            if (status != null) query = query.Where(p => p.Status == status);
            if (propertyId != null) query = query.Where(p => p.Lease != null && p.Lease.Unit.PropertyId == propertyId);
            if (unitTypeId != null) query = query.Where(p => p.Lease != null && p.Lease.Unit.UnitTypeId == unitTypeId);

            if (from != null)
            {
                var start = DateTime.SpecifyKind(from.Value.Date, DateTimeKind.Utc);
                query = query.Where(p => p.ReceivedDate >= start);
            }

            if (to != null)
            {
                var end = DateTime.SpecifyKind(to.Value.Date, DateTimeKind.Utc);
                query = query.Where(p => p.ReceivedDate <= end);
            }

            var totalCount = await query.CountAsync();
            var collected = await query.Where(p => p.Status == PaymentStatus.Posted)
                .SumAsync(p => (decimal?)p.Amount) ?? 0m;
            var reversedCount = await query.CountAsync(p => p.Status == PaymentStatus.Reversed);

            var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)PageSize));
            page = Math.Min(Math.Max(page, 1), totalPages);

            var items = await query
                .OrderByDescending(p => p.ReceivedDate).ThenByDescending(p => p.Id)
                .Skip((page - 1) * PageSize)
                .Take(PageSize)
                .ToListAsync();

            ViewBag.Properties = await _boma.Properties.Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.Name).ToListAsync();
            ViewBag.UnitTypes = await _boma.UnitTypes.Where(t => t.CompanyId == companyId && (propertyId == null || _boma.Units.Any(u => u.UnitTypeId == t.Id && u.PropertyId == propertyId))).OrderBy(t => t.Name).ToListAsync();

            return View(new PaymentsIndexViewModel
            {
                Items = items,
                Page = page,
                PageSize = PageSize,
                TotalCount = totalCount,
                Collected = collected,
                ReversedCount = reversedCount,
                Q = q,
                Method = method,
                Status = status,
                From = from,
                To = to,
                PropertyId = propertyId,
                UnitTypeId = unitTypeId
            });
        }

        [HttpGet]
        public async Task<IActionResult> ExportCsv(
            string? q, PaymentMethod? method, PaymentStatus? status, DateTime? from, DateTime? to,
            int? propertyId, int? unitTypeId, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var query = _boma.Payments.AsNoTracking()
                .Include(p => p.Allocations)
                .Include(p => p.Lease).ThenInclude(l => l!.Tenant)
                .Include(p => p.Lease).ThenInclude(l => l!.Unit).ThenInclude(u => u.Property)
                .Include(p => p.Lease).ThenInclude(l => l!.Unit).ThenInclude(u => u.UnitType)
                .Where(p => p.CompanyId == companyId);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var like = Like(q);
                query = query.Where(p => EF.Functions.ILike(p.ReceiptNumber, like)
                    || (p.ExternalReference != null && EF.Functions.ILike(p.ExternalReference, like))
                    || (p.PayerName != null && EF.Functions.ILike(p.PayerName, like))
                    || (p.PayerPhone != null && EF.Functions.ILike(p.PayerPhone, like))
                    || (p.Lease != null && (EF.Functions.ILike(p.Lease.Tenant.Name, like)
                        || (p.Lease.Tenant.Phone != null && EF.Functions.ILike(p.Lease.Tenant.Phone, like))
                        || EF.Functions.ILike(p.Lease.Unit.UnitNumber, like))));
            }
            if (method != null) query = query.Where(p => p.Method == method);
            if (status != null) query = query.Where(p => p.Status == status);
            if (propertyId != null) query = query.Where(p => p.Lease != null && p.Lease.Unit.PropertyId == propertyId);
            if (unitTypeId != null) query = query.Where(p => p.Lease != null && p.Lease.Unit.UnitTypeId == unitTypeId);
            if (from != null) query = query.Where(p => p.ReceivedDate >= DateTime.SpecifyKind(from.Value.Date, DateTimeKind.Utc));
            if (to != null) query = query.Where(p => p.ReceivedDate <= DateTime.SpecifyKind(to.Value.Date, DateTimeKind.Utc));
            var items = await query.OrderByDescending(p => p.ReceivedDate).ThenByDescending(p => p.Id).ToListAsync(ct);
            var bytes = BomaExcelCsv.Create(
                new[] { "Receipt", "Transaction reference", "Received", "Payer", "Payer phone", "Tenant", "Property", "Unit", "Amount", "Method", "Status", "Applied", "Unallocated credit", "Notes" },
                items.Select(p => new object?[] { p.ReceiptNumber, p.ExternalReference, p.ReceivedDate,
                    p.PayerName, p.PayerPhone, p.Lease?.Tenant.Name, p.Lease?.Unit.Property.Name,
                    p.Lease?.Unit.UnitNumber, p.Amount, p.Method.ToString(), p.Status.ToString(),
                    p.Status == PaymentStatus.Posted ? p.Allocations.Sum(a => a.Amount) : 0m,
                    p.Status == PaymentStatus.Posted ? p.UnallocatedAmount : 0m, p.Notes }));
            return File(bytes, "text/csv; charset=utf-8", $"payments-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        // ==================== RECORD ====================

        [HttpGet]
        public async Task<IActionResult> Create(int? leaseId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var vm = new RecordPaymentViewModel
            {
                LeaseId = leaseId ?? 0,
                Method = PaymentMethod.Mpesa,
                ReceivedDate = DateTime.UtcNow.Date
            };

            await LoadLeasesAsync(vm, companyId.Value);
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(RecordPaymentViewModel vm, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            ModelState.Remove(nameof(RecordPaymentViewModel.Leases));

            if (!ModelState.IsValid)
            {
                await LoadLeasesAsync(vm, companyId.Value);
                return View(vm);
            }

            PaymentRecordResult result;

            try
            {
                result = await _payments.RecordAsync(new RecordPaymentRequest
                {
                    CompanyId = companyId.Value,
                    LeaseId = vm.LeaseId,
                    Amount = vm.Amount,
                    AllocationType = vm.AllocationType,
                    Method = vm.Method,
                    ReceivedDate = vm.ReceivedDate,
                    ExternalReference = vm.ExternalReference,
                    PayerName = vm.PayerName,
                    PayerPhone = vm.PayerPhone,
                    Notes = vm.Notes,
                    UserId = User.FindFirstValue(ClaimTypes.NameIdentifier)
                }, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Recording a payment failed for lease {LeaseId}.", vm.LeaseId);
                result = new PaymentRecordResult(false, "Something went wrong, and nothing was saved. Please try again.");
            }

            if (!result.Success)
            {
                ModelState.AddModelError(string.Empty, result.Message);
                await LoadLeasesAsync(vm, companyId.Value);
                return View(vm);
            }

            TempData["StatusMessage"] = result.Message;
            if (result.PaymentId.HasValue)
            {
                try
                {
                    var sent = await _receipts.SendAsync(companyId.Value, result.PaymentId.Value, ct: ct);
                    TempData["StatusMessage"] += $" Receipt: {sent.Sent} sent, {sent.Failed} failed, {sent.Skipped} skipped.";
                    if (!string.IsNullOrWhiteSpace(sent.Details)) TempData["ReceiptDetails"] = sent.Details;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Payment {PaymentId} was recorded but its receipt could not be sent.", result.PaymentId.Value);
                    TempData["ReceiptDetails"] = "The payment was recorded. Receipt delivery failed; open its receipt page to retry.";
                }
                return RedirectToAction(nameof(Receipt), new { id = result.PaymentId.Value });
            }
            return RedirectToAction("Detail", "Leases", new { id = vm.LeaseId });
        }

        [HttpGet]
        public async Task<IActionResult> Receipt(int id, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var payment = await ReceiptQuery(companyId.Value, id).FirstOrDefaultAsync(ct);
            if (payment == null) return NotFound();
            var notices = await _boma.PaymentReceiptNotices.AsNoTracking()
                .Where(n => n.CompanyId == companyId && n.PaymentId == id)
                .OrderBy(n => n.Channel).ToListAsync(ct);
            return View(new PaymentReceiptViewModel(payment, notices));
        }

        [HttpGet]
        public async Task<IActionResult> DownloadReceiptPdf(int id, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var payment = await ReceiptQuery(companyId.Value, id).FirstOrDefaultAsync(ct);
            if (payment == null) return NotFound();
            if (payment.Lease == null) return BadRequest("This payment is not matched to a tenant.");
            var pdf = BomaPaymentReceiptPdfGenerator.Generate(payment);
            return File(pdf, "application/pdf", $"{payment.ReceiptNumber}.pdf");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResendReceipt(int id, bool sendSms, bool sendEmail, bool sendWhatsApp, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            if (!await _boma.Payments.AnyAsync(p => p.Id == id && p.CompanyId == companyId, ct)) return NotFound();
            var result = await _receipts.SendAsync(companyId.Value, id, resend: true, sendSms: sendSms,
                sendEmail: sendEmail, ct: ct, sendWhatsApp: sendWhatsApp);
            TempData[result.Failed > 0 ? "ErrorMessage" : "StatusMessage"] =
                $"Receipt resend: {result.Sent} sent, {result.Failed} failed, {result.Skipped} skipped. {result.Details}";
            return RedirectToAction(nameof(Receipt), new { id });
        }

        private IQueryable<Payment> ReceiptQuery(int companyId, int paymentId) =>
            _boma.Payments.AsNoTracking()
                .Include(p => p.Lease).ThenInclude(l => l!.Tenant)
                .Include(p => p.Lease).ThenInclude(l => l!.Unit).ThenInclude(u => u.Property)
                .Include(p => p.Allocations).ThenInclude(a => a.Invoice)
                .Include(p => p.Allocations).ThenInclude(a => a.WaterBill)
                .Where(p => p.Id == paymentId && p.CompanyId == companyId);

        // ==================== REVERSE ====================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Reverse(int id, string? reason, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            PaymentReverseResult result;

            try
            {
                result = await _payments.ReverseAsync(
                    companyId.Value, id, reason, User.FindFirstValue(ClaimTypes.NameIdentifier), ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Reversing payment {PaymentId} failed.", id);
                result = new PaymentReverseResult(false, "Something went wrong, and nothing was changed. Please try again.");
            }

            if (result.Success) TempData["StatusMessage"] = result.Message;
            else TempData["ErrorMessage"] = result.Message;

            return RedirectToAction(nameof(Index));
        }

        // ==================== HELPERS ====================

        // Active leases, plus ended leases that still owe money, with what each owes.
        private async Task LoadLeasesAsync(RecordPaymentViewModel vm, int companyId)
        {
            var owing = await _boma.Invoices
                .Where(i => i.CompanyId == companyId
                         && (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid))
                .GroupBy(i => i.LeaseId)
                .Select(g => new { LeaseId = g.Key, Balance = g.Sum(i => i.TotalAmount - i.AmountPaid) })
                .ToListAsync();

            var waterBills = await _boma.WaterBills.AsNoTracking().Include(b => b.Allocations).ThenInclude(a => a.Payment)
                .Where(b => b.CompanyId == companyId).ToListAsync();
            var waterOwing = waterBills.GroupBy(b => b.LeaseId).ToDictionary(g => g.Key,
                g => g.Sum(b => Math.Max(0, b.Amount - b.Allocations.Where(a => a.Payment.Status == PaymentStatus.Posted).Sum(a => a.Amount))));
            var invoiceOwing = owing.ToDictionary(o => o.LeaseId, o => o.Balance);

            var owingIds = invoiceOwing.Keys.Concat(waterOwing.Where(b => b.Value > 0).Select(b => b.Key)).Distinct().ToList();

            var leases = await _boma.Leases
                .Include(l => l.Tenant)
                .Include(l => l.Unit).ThenInclude(u => u.Property)
                .Where(l => l.Unit.Property.CompanyId == companyId && (l.IsActive || owingIds.Contains(l.Id)))
                .OrderBy(l => l.Tenant.Name)
                .ToListAsync();

            vm.Leases = leases
                .Select(l => new LeaseOption(
                    l.Id,
                    $"{l.Tenant.Name} - {l.Unit.Property.Name}, unit {l.Unit.UnitNumber}" + (l.IsActive ? "" : " (ended)"),
                    invoiceOwing.GetValueOrDefault(l.Id) + waterOwing.GetValueOrDefault(l.Id)))
                .ToList();
        }

        // A search term as a safe ILIKE pattern: the user's % and _ are matched literally.
        private static string Like(string term) =>
            "%" + term.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
    }

    public record LeaseOption(int Id, string Label, decimal Balance);

    public record PaymentReceiptViewModel(Payment Payment, List<BomaPaymentReceiptNotice> Notices);

    public class RecordPaymentViewModel
    {
        [Range(1, int.MaxValue, ErrorMessage = "Choose a lease.")]
        public int LeaseId { get; set; }

        [Range(0.01, 50000000, ErrorMessage = "Enter an amount greater than zero.")]
        public decimal Amount { get; set; }

        public PaymentAllocationType AllocationType { get; set; } = PaymentAllocationType.RentAndCharges;

        public PaymentMethod Method { get; set; } = PaymentMethod.Mpesa;

        [DataType(DataType.Date)]
        public DateTime ReceivedDate { get; set; }

        [MaxLength(60)]
        public string? ExternalReference { get; set; }

        [MaxLength(120)]
        public string? PayerName { get; set; }

        [MaxLength(20)]
        public string? PayerPhone { get; set; }

        [MaxLength(300)]
        public string? Notes { get; set; }

        public List<LeaseOption> Leases { get; set; } = new();
    }

    public class PaymentsIndexViewModel
    {
        public List<Payment> Items { get; set; } = new();
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int TotalCount { get; set; }
        public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
        public decimal Collected { get; set; }
        public int ReversedCount { get; set; }

        public string? Q { get; set; }
        public PaymentMethod? Method { get; set; }
        public PaymentStatus? Status { get; set; }
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public int? PropertyId { get; set; }
        public int? UnitTypeId { get; set; }

        public bool IsFiltered =>
            !string.IsNullOrWhiteSpace(Q) || Method != null || Status != null || From != null || To != null || PropertyId != null || UnitTypeId != null;
    }
}

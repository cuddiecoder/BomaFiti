using Microsoft.EntityFrameworkCore;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;

namespace Trustline.Boma.Services
{
    public class RecordPaymentRequest
    {
        public int CompanyId { get; set; }
        public int LeaseId { get; set; }
        public decimal Amount { get; set; }
        public PaymentMethod Method { get; set; }
        public DateTime ReceivedDate { get; set; }

        /// <summary>M-Pesa code or bank transaction id. Required for M-Pesa and bank payments.</summary>
        public string? ExternalReference { get; set; }

        public string? AccountReference { get; set; }
        public string? PayerName { get; set; }
        public string? PayerPhone { get; set; }
        public string? Notes { get; set; }

        public PaymentAllocationType AllocationType { get; set; } = PaymentAllocationType.Combined;

        /// <summary>Null when the payment arrives automatically.</summary>
        public string? UserId { get; set; }
    }

    public record PaymentAllocationLine(string InvoiceNumber, decimal Amount, bool PaidInFull);

    public record PaymentRecordResult(
        bool Success,
        string Message,
        string? ReceiptNumber = null,
        int? PaymentId = null,
        decimal Credit = 0,
        IReadOnlyList<PaymentAllocationLine>? Lines = null);

    public record PaymentReverseResult(bool Success, string Message);

    public interface IPaymentService
    {
        Task<PaymentRecordResult> RecordAsync(RecordPaymentRequest request, CancellationToken ct = default);

        Task<PaymentReverseResult> ReverseAsync(
            int companyId, int paymentId, string? reason, string? userId, CancellationToken ct = default);
    }

    /// <summary>
    /// Records money received and applies it to the lease's unpaid invoices,
    /// oldest first. Whatever is left over stays as the tenant's credit.
    /// </summary>
    public class PaymentService : IPaymentService
    {
        // Advisory-lock keys. One per lease, so two payments for the same lease can
        // never both read the same invoice balance. One per company, so receipt
        // numbers cannot collide.
        internal const long LeaseLockBase = 7_100_000_000L;
        private const long CompanyLockBase = 7_200_000_000L;

        private const decimal MaxAmount = 50_000_000m;

        private readonly BomaDbContext _db;

        public PaymentService(BomaDbContext db)
        {
            _db = db;
        }

        public async Task<PaymentRecordResult> RecordAsync(RecordPaymentRequest req, CancellationToken ct = default)
        {
            _db.ChangeTracker.Clear();

            PaymentRecordResult Reject(string why) => new(false, why);

            if (!Enum.IsDefined(req.AllocationType)) return Reject("Choose whether this payment is for water, rent and other charges, or all outstanding bills.");

            var amount = Math.Round(req.Amount, 2, MidpointRounding.AwayFromZero);
            if (amount <= 0) return Reject("Enter an amount greater than zero.");
            if (amount > MaxAmount) return Reject("That amount looks too large. Check it and try again.");

            var today = DateTime.UtcNow.Date;
            if (req.ReceivedDate.Year < 2000) return Reject("Enter a valid payment date.");
            var received = DateTime.SpecifyKind(req.ReceivedDate.Date, DateTimeKind.Utc);
            if (received > today) return Reject("The payment date cannot be in the future.");

            var external = string.IsNullOrWhiteSpace(req.ExternalReference)
                ? null
                : req.ExternalReference.Trim().ToUpperInvariant();

            if (external != null && external.Length > 60) return Reject("The transaction reference is too long.");

            if ((req.Method == PaymentMethod.Mpesa || req.Method == PaymentMethod.Bank) && external == null)
            {
                return Reject("Enter the M-Pesa code or bank reference. It protects against recording the same payment twice.");
            }

            var lease = await _db.Leases.AsNoTracking()
                .Include(l => l.Tenant)
                .Include(l => l.Unit).ThenInclude(u => u.Property)
                .FirstOrDefaultAsync(l => l.Id == req.LeaseId && l.Unit.Property.CompanyId == req.CompanyId, ct);

            if (lease == null) return Reject("Lease not found.");

            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            await _db.Database.ExecuteSqlRawAsync(
                "SELECT pg_advisory_xact_lock({0})", new object[] { LeaseLockBase + lease.Id }, ct);
            await _db.Database.ExecuteSqlRawAsync(
                "SELECT pg_advisory_xact_lock({0})", new object[] { CompanyLockBase + req.CompanyId }, ct);

            // These checks run after the lock, so two simultaneous requests cannot both pass.
            if (external != null)
            {
                var already = await _db.Payments.AsNoTracking()
                    .Where(p => p.CompanyId == req.CompanyId && p.ExternalReference == external)
                    .Select(p => p.ReceiptNumber)
                    .FirstOrDefaultAsync(ct);

                if (already != null) return Reject($"That transaction reference was already recorded as {already}.");
            }

            var since = DateTime.UtcNow.AddMinutes(-2);
            var repeat = await _db.Payments.AsNoTracking()
                .Where(p => p.CompanyId == req.CompanyId && p.LeaseId == lease.Id
                         && p.Amount == amount
                         && p.Method == req.Method
                         && p.ReceivedDate == received
                         && p.Status == PaymentStatus.Posted
                         && p.RecordedAtUtc >= since)
                .Select(p => p.ReceiptNumber)
                .FirstOrDefaultAsync(ct);

            if (repeat != null)
            {
                return Reject(
                    $"A payment with the same amount, method and date was recorded a moment ago ({repeat}). " +
                    "If it really is a second payment, wait two minutes and record it again.");
            }

            var openInvoices = (await _db.Invoices
                .Where(i => i.CompanyId == req.CompanyId && i.LeaseId == lease.Id
                         && (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid))
                .Include(i => i.Lines)
                .OrderBy(i => i.DueDate).ThenBy(i => i.IssuedDate).ThenBy(i => i.Id)
                .ToListAsync(ct))
                .Where(i => i.BalanceDue > 0)
                .ToList();
            var existingAllocations = await _db.PaymentAllocations.Include(a => a.Payment)
                .Where(a => a.InvoiceId != null && openInvoices.Select(i => i.Id).Contains(a.InvoiceId.Value)
                    && a.Payment.Status == PaymentStatus.Posted).ToListAsync(ct);
            var openWaterBills = await _db.WaterBills.Include(b => b.Allocations).ThenInclude(a => a.Payment)
                .Where(b => b.CompanyId == req.CompanyId && b.LeaseId == lease.Id)
                .OrderBy(b => b.UsageMonth).ThenBy(b => b.Id).ToListAsync(ct);
            openWaterBills = openWaterBills.Where(b => b.Amount > b.Paid).ToList();

            var payment = new Payment
            {
                CompanyId = req.CompanyId,
                LeaseId = lease.Id,
                Amount = amount,
                Method = req.Method,
                Status = PaymentStatus.Posted,
                ReceiptNumber = await NextReceiptNumberAsync(req.CompanyId, today, ct),
                ExternalReference = external,
                AccountReference = Trim(req.AccountReference, 60),
                PayerName = Trim(req.PayerName, 120),
                PayerPhone = Trim(req.PayerPhone, 20),
                ReceivedDate = received,
                Notes = Trim(req.Notes, 300),
                RecordedAtUtc = DateTime.UtcNow,
                RecordedByUserId = req.UserId
            };

            var lines = new List<PaymentAllocationLine>();
            var remaining = amount;

            var receivables = new List<(DateTime Date, Invoice? Invoice, WaterBill? WaterBill, decimal Due)>();
            foreach (var invoice in openInvoices)
            {
                var allocs = existingAllocations.Where(a => a.InvoiceId == invoice.Id).ToList();
                var waterPaid = allocs.Where(a => a.Type == PaymentAllocationType.Water).Sum(a => a.Amount);
                var rentPaid = allocs.Where(a => a.Type == PaymentAllocationType.RentAndCharges).Sum(a => a.Amount);
                var combined = allocs.Where(a => a.Type == PaymentAllocationType.Combined).Sum(a => a.Amount);
                var nonWater = Math.Max(0, invoice.TotalAmount - invoice.WaterAmount);
                var waterRemaining = Math.Max(0, invoice.WaterAmount - waterPaid - Math.Max(0, combined - nonWater));
                var rentRemaining = Math.Max(0, nonWater - rentPaid - Math.Max(0, combined - invoice.WaterAmount));
                if (req.AllocationType == PaymentAllocationType.Water && waterRemaining > 0)
                    receivables.Add((invoice.DueDate, invoice, null, waterRemaining));
                else if (req.AllocationType == PaymentAllocationType.RentAndCharges && rentRemaining > 0)
                    receivables.Add((invoice.DueDate, invoice, null, rentRemaining));
                else if (req.AllocationType == PaymentAllocationType.Combined && invoice.BalanceDue > 0)
                    receivables.Add((invoice.DueDate, invoice, null, invoice.BalanceDue));
            }

            if (req.AllocationType is PaymentAllocationType.Water or PaymentAllocationType.Combined)
                receivables.AddRange(openWaterBills.Select(b => (b.UsageMonth, (Invoice?)null, (WaterBill?)b, b.Amount - b.Paid)));

            foreach (var item in receivables.OrderBy(r => r.Date).ThenBy(r => r.Invoice?.Id ?? r.WaterBill!.Id))
            {
                if (remaining <= 0) break;
                var apply = Math.Min(remaining, item.Due);
                if (item.WaterBill != null)
                {
                    payment.Allocations.Add(new PaymentAllocation { WaterBill = item.WaterBill, Amount = apply, Type = PaymentAllocationType.Water });
                    lines.Add(new PaymentAllocationLine($"Water {item.WaterBill.UsageMonth:MMM yyyy}", apply, item.Due <= apply));
                }
                else
                {
                    var invoice = item.Invoice!;
                    payment.Allocations.Add(new PaymentAllocation { Invoice = invoice, Amount = apply, Type = req.AllocationType });
                    invoice.AmountPaid += apply;
                    invoice.Status = invoice.AmountPaid >= invoice.TotalAmount ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
                    lines.Add(new PaymentAllocationLine(invoice.InvoiceNumber, apply, invoice.Status == InvoiceStatus.Paid));
                }
                remaining -= apply;
            }

            var existingCredits = await _db.Payments.AsNoTracking()
                .Where(p => p.CompanyId == req.CompanyId && p.LeaseId == lease.Id
                         && p.Status == PaymentStatus.Posted)
                .Select(p => p.Amount - (p.Allocations.Sum(a => (decimal?)a.Amount) ?? 0m))
                .ToListAsync(ct);
            payment.BalanceAfterPayment = BomaPaymentBalanceRules.AfterPayment(
                openInvoices.Select(i => i.TotalAmount - i.AmountPaid)
                    .Concat(openWaterBills.Select(b => b.Amount - b.Paid)), existingCredits, remaining);

            _db.Payments.Add(payment);

            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex, "ExternalReference"))
            {
                _db.ChangeTracker.Clear();
                return Reject("That transaction reference was already recorded.");
            }

            await tx.CommitAsync(ct);

            var ci = CultureInfo.InvariantCulture;
            var message = $"{payment.ReceiptNumber}: KSh {amount.ToString("N2", ci)} received from {lease.Tenant.Name}.";

            if (lines.Count > 0)
            {
                message += " Applied to " + string.Join("; ", lines.Select(l =>
                    $"{l.InvoiceNumber} KSh {l.Amount.ToString("N2", ci)}" + (l.PaidInFull ? " (paid in full)" : "")));
                message += ".";
            }

            if (remaining > 0)
            {
                message += lines.Count == 0
                    ? $" No unpaid invoices, so KSh {remaining.ToString("N2", ci)} is held as credit."
                    : $" KSh {remaining.ToString("N2", ci)} is held as credit.";
            }

            return new PaymentRecordResult(
                true, message, payment.ReceiptNumber, payment.Id, remaining, lines);
        }

        /// <summary>
        /// Reverses a payment. The payment is kept, marked Reversed with the reason,
        /// and every invoice it paid has its paid amount recalculated from the
        /// payments that are still posted, so the totals cannot drift.
        /// </summary>
        public async Task<PaymentReverseResult> ReverseAsync(
            int companyId, int paymentId, string? reason, string? userId, CancellationToken ct = default)
        {
            _db.ChangeTracker.Clear();

            var why = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            if (why == null || why.Length < 5)
            {
                return new PaymentReverseResult(false, "Give a reason of at least five characters.");
            }

            if (why.Length > 300) why = why.Substring(0, 300);

            var leaseId = await _db.Payments.AsNoTracking()
                .Where(p => p.Id == paymentId && p.CompanyId == companyId)
                .Select(p => p.LeaseId)
                .FirstOrDefaultAsync(ct);

            var exists = await _db.Payments.AsNoTracking()
                .AnyAsync(p => p.Id == paymentId && p.CompanyId == companyId, ct);

            if (!exists) return new PaymentReverseResult(false, "Payment not found.");

            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            // The same per-lease lock as recording a payment, so a reversal and a new
            // payment for one lease cannot work from the same invoice balances.
            if (leaseId != null)
            {
                await _db.Database.ExecuteSqlRawAsync(
                    "SELECT pg_advisory_xact_lock({0})", new object[] { LeaseLockBase + leaseId.Value }, ct);
            }

            var payment = await _db.Payments
                .Include(p => p.Allocations)
                .FirstOrDefaultAsync(p => p.Id == paymentId && p.CompanyId == companyId, ct);

            if (payment == null) return new PaymentReverseResult(false, "Payment not found.");

            if (payment.Status == PaymentStatus.Reversed)
            {
                return new PaymentReverseResult(false, $"{payment.ReceiptNumber} was already reversed.");
            }

            payment.Status = PaymentStatus.Reversed;
            payment.ReversedAtUtc = DateTime.UtcNow;
            payment.ReversalReason = why;
            payment.ReversedByUserId = userId;

            foreach (var invoiceId in payment.Allocations.Where(a => a.InvoiceId != null).Select(a => a.InvoiceId!.Value).Distinct().ToList())
            {
                var invoice = await _db.Invoices.FirstAsync(i => i.Id == invoiceId && i.CompanyId == companyId, ct);

                var stillPaid = await _db.PaymentAllocations
                    .Where(a => a.InvoiceId == invoiceId && a.Invoice != null && a.Invoice.CompanyId == companyId
                             && a.PaymentId != payment.Id
                             && a.Payment.Status == PaymentStatus.Posted)
                    .SumAsync(a => (decimal?)a.Amount, ct) ?? 0m;

                invoice.AmountPaid = stillPaid;

                if (invoice.Status != InvoiceStatus.Void)
                {
                    invoice.Status = stillPaid >= invoice.TotalAmount
                        ? InvoiceStatus.Paid
                        : stillPaid > 0 ? InvoiceStatus.PartiallyPaid : InvoiceStatus.Issued;
                }
            }

            foreach (var waterBillId in payment.Allocations.Where(a => a.WaterBillId != null).Select(a => a.WaterBillId!.Value).Distinct())
            {
                var bill = await _db.WaterBills.FirstOrDefaultAsync(b => b.Id == waterBillId && b.CompanyId == companyId, ct);
                if (bill == null) continue;
                // Water bill balances are derived from posted allocation rows; no cached total needs updating.
            }

            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            var ci = CultureInfo.InvariantCulture;
            return new PaymentReverseResult(true,
                $"{payment.ReceiptNumber} (KSh {payment.Amount.ToString("N2", ci)}) was reversed. Any invoices it paid are open again.");
        }

        // REC-2026-0001, numbered per company per year. Called while holding the
        // company lock, so two payments never get the same number.
        private async Task<string> NextReceiptNumberAsync(int companyId, DateTime when, CancellationToken ct)
        {
            var prefix = $"REC-{when.ToString("yyyy", CultureInfo.InvariantCulture)}-";

            var last = await _db.Payments
                .Where(p => p.CompanyId == companyId && p.ReceiptNumber.StartsWith(prefix))
                .OrderByDescending(p => p.ReceiptNumber.Length)
                .ThenByDescending(p => p.ReceiptNumber)
                .Select(p => p.ReceiptNumber)
                .FirstOrDefaultAsync(ct);

            var next = 1;
            if (last != null && int.TryParse(last.Substring(prefix.Length), out var n))
            {
                next = n + 1;
            }

            return $"{prefix}{next:0000}";
        }

        private static string? Trim(string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var t = value.Trim();
            return t.Length > max ? t.Substring(0, max) : t;
        }

        private static bool IsUniqueViolation(DbUpdateException ex, string constraintFragment) =>
            ex.InnerException is PostgresException pg
            && pg.SqlState == PostgresErrorCodes.UniqueViolation
            && (pg.ConstraintName?.Contains(constraintFragment, StringComparison.OrdinalIgnoreCase) ?? false);
    }
}

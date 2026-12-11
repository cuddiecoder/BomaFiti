using Microsoft.EntityFrameworkCore;
using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;

namespace Trustline.Boma.Services
{
    public record InvoiceVoidResult(bool Success, string Message);

    public interface IInvoiceVoidService
    {
        Task<InvoiceVoidResult> VoidAsync(
            int companyId, int invoiceId, string? reason, string? userId, CancellationToken ct = default);
    }

    /// <summary>
    /// Voids an invoice: it is kept, marked Void with a reason, and never deleted.
    /// The water readings and extra charges it billed are released, so the next
    /// invoice for that month picks them up again.
    /// </summary>
    public class InvoiceVoidService : IInvoiceVoidService
    {
        private readonly BomaDbContext _db;

        public InvoiceVoidService(BomaDbContext db)
        {
            _db = db;
        }

        public async Task<InvoiceVoidResult> VoidAsync(
            int companyId, int invoiceId, string? reason, string? userId, CancellationToken ct = default)
        {
            _db.ChangeTracker.Clear();

            InvoiceVoidResult Fail(string why) => new(false, why);

            var why = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            if (why == null || why.Length < 5) return Fail("Give a reason of at least five characters.");
            if (why.Length > 300) why = why.Substring(0, 300);

            var leaseId = await _db.Invoices.AsNoTracking()
                .Where(i => i.Id == invoiceId && i.CompanyId == companyId)
                .Select(i => (int?)i.LeaseId)
                .FirstOrDefaultAsync(ct);

            if (leaseId == null) return Fail("Invoice not found.");

            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            // The lock recording a payment also takes. A payment and a void for the
            // same lease can never run at the same moment: whichever gets the lock
            // first finishes before the other looks at the invoice.
            await _db.Database.ExecuteSqlRawAsync(
                "SELECT pg_advisory_xact_lock({0})",
                new object[] { PaymentService.LeaseLockBase + leaseId.Value }, ct);

            var invoice = await _db.Invoices
                .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == companyId, ct);

            if (invoice == null) return Fail("Invoice not found.");
            if (invoice.Status == InvoiceStatus.Void) return Fail($"{invoice.InvoiceNumber} is already void.");

            var receipts = await _db.PaymentAllocations
                .Where(a => a.InvoiceId == invoiceId && a.Payment.Status == PaymentStatus.Posted)
                .Select(a => a.Payment.ReceiptNumber)
                .Distinct()
                .ToListAsync(ct);

            if (receipts.Count > 0)
            {
                return Fail(
                    $"Payments are still applied to {invoice.InvoiceNumber} ({string.Join(", ", receipts)}). " +
                    "Reverse them first, then void the invoice.");
            }

            var readings = await _db.WaterMeterReadings.Where(r => r.InvoiceId == invoiceId).ToListAsync(ct);
            foreach (var reading in readings)
            {
                reading.InvoiceId = null;
            }

            var charges = await _db.LeaseCharges.Where(c => c.InvoiceId == invoiceId).ToListAsync(ct);
            foreach (var charge in charges)
            {
                charge.InvoiceId = null;
                if (charge.Status == LeaseChargeStatus.Invoiced) charge.Status = LeaseChargeStatus.Pending;
            }

            invoice.Status = InvoiceStatus.Void;
            invoice.AmountPaid = 0;
            invoice.VoidedAtUtc = DateTime.UtcNow;
            invoice.VoidReason = why;
            invoice.VoidedByUserId = userId;

            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            var message = $"{invoice.InvoiceNumber} was voided.";
            if (readings.Count > 0 || charges.Count > 0)
            {
                message += $" {readings.Count.ToString(CultureInfo.InvariantCulture)} water reading(s) and " +
                           $"{charges.Count.ToString(CultureInfo.InvariantCulture)} extra charge(s) are free to be billed again.";
            }

            return new InvoiceVoidResult(true, message);
        }
    }
}

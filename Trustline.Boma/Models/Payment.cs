using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;

namespace Trustline.Boma.Models
{
    // Stored as numbers in the database: never reorder or renumber.
    public enum PaymentMethod
    {
        Cash = 0,
        Mpesa = 1,
        Bank = 2,
        Cheque = 3,
        Other = 4
    }

    public enum PaymentStatus
    {
        Posted = 0,
        Reversed = 1
    }

    /// <summary>
    /// Money received. A payment is never deleted: a mistake is reversed, with a
    /// reason, so the ledger always shows what happened.
    /// </summary>
    public class Payment
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        /// <summary>
        /// Null until the payment is matched to a lease. A receipt that arrives
        /// automatically (M-Pesa, bank) and cannot be matched waits here for a
        /// person to assign it.
        /// </summary>
        public int? LeaseId { get; set; }
        public Lease? Lease { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal Amount { get; set; }

        /// <summary>
        /// Net account balance immediately after this payment was posted.
        /// Positive is still owed; negative is unapplied tenant credit.
        /// Null is retained for historical rows written before receipts were introduced.
        /// </summary>
        [Column(TypeName = "decimal(12,2)")]
        public decimal? BalanceAfterPayment { get; set; }

        public PaymentMethod Method { get; set; }

        public PaymentStatus Status { get; set; } = PaymentStatus.Posted;

        [Required, MaxLength(30)]
        public string ReceiptNumber { get; set; } = string.Empty;

        /// <summary>
        /// The M-Pesa receipt code or bank transaction id. Unique per company when
        /// present, so the same transaction can never be recorded twice, even if a
        /// provider sends its notification again.
        /// </summary>
        [MaxLength(60)]
        public string? ExternalReference { get; set; }

        /// <summary>What the payer typed as the account number. Kept for matching and audit.</summary>
        [MaxLength(60)]
        public string? AccountReference { get; set; }

        [MaxLength(120)]
        public string? PayerName { get; set; }

        [MaxLength(20)]
        public string? PayerPhone { get; set; }

        public DateTime ReceivedDate { get; set; }

        [MaxLength(300)]
        public string? Notes { get; set; }

        public DateTime RecordedAtUtc { get; set; } = DateTime.UtcNow;

        /// <summary>Null means the payment arrived automatically.</summary>
        public string? RecordedByUserId { get; set; }

        public DateTime? ReversedAtUtc { get; set; }

        [MaxLength(300)]
        public string? ReversalReason { get; set; }

        public string? ReversedByUserId { get; set; }

        public ICollection<PaymentAllocation> Allocations { get; set; } = new List<PaymentAllocation>();

        /// <summary>The part applied to invoices. Only meaningful when Allocations is loaded.</summary>
        [NotMapped]
        public decimal AllocatedAmount => Allocations.Sum(a => a.Amount);

        /// <summary>
        /// The part not yet applied to any invoice: an overpayment, or a payment
        /// made before an invoice exists. It is the tenant's credit.
        /// </summary>
        [NotMapped]
        public decimal UnallocatedAmount => Status == PaymentStatus.Posted ? Amount - AllocatedAmount : 0;
    }
}

using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BomaFiti.Models
{
    public enum MpesaTransactionStatus
    {
        Pending = 1,
        Completed = 2,
        Failed = 3,
        PaymentReceivedCreditPending = 4,

        /// <summary>
        /// A C2B payment arrived whose account reference matched no tenant's
        /// PaybillAccountRef. Money has been received and nobody knows whose
        /// it is - held here for manual matching rather than silently
        /// dropped or misattributed to a guess.
        /// </summary>
        Unreconciled = 5
    }

    public enum MpesaTransactionSource
    {
        /// <summary>Initiated from within the app; we know the tenant before payment happens.</summary>
        StkPush = 1,

        /// <summary>
        /// Paid directly from the customer's phone via Pay Bill, with no
        /// prior interaction with this app. The tenant is identified only by
        /// whatever account reference they typed, which is why this path
        /// needs its own unreconciled state that StkPush does not.
        /// </summary>
        C2B = 2
    }

    public class MpesaTransaction
    {
        public int Id { get; set; }

        /// <summary>
        /// Nullable because a C2B payment with an unmatched reference has no
        /// tenant to attach to until someone resolves it manually.
        /// </summary>
        public int? CompanyId { get; set; }

        public MpesaTransactionSource Source { get; set; } = MpesaTransactionSource.StkPush;

        /// <summary>
        /// The paying number. For StkPush this is the real number we sent
        /// the push to. For C2B this is MASKED by Safaricom
        /// (e.g. "2547 * 126") and is display-only - never usable to
        /// contact the payer or match them against a customer record.
        /// </summary>
        [Required, MaxLength(20)]
        public string PhoneNumber { get; set; } = string.Empty;

        [Column(TypeName = "decimal(18,2)")]
        public decimal AmountKes { get; set; }

        /// <summary>STK push only. Daraja's identifier for the push request.</summary>
        [MaxLength(60)]
        public string? MerchantRequestId { get; set; }

        /// <summary>
        /// STK push only - the idempotency key for that path. The callback
        /// carries it back and a transaction is processed once per
        /// CheckoutRequestId regardless of how many times Safaricom retries.
        /// </summary>
        [MaxLength(60)]
        public string? CheckoutRequestId { get; set; }

        /// <summary>
        /// C2B only - Safaricom's transaction ID, and the idempotency key for
        /// this path. C2B has no CheckoutRequestId, since nothing in this app
        /// initiated the payment.
        /// </summary>
        [MaxLength(30)]
        public string? TransId { get; set; }

        [MaxLength(20)]
        public string? MpesaReceiptNumber { get; set; }

        /// <summary>
        /// What the payer actually typed as the account number. Recorded even
        /// when it matches, and essential when it does not - this is the only
        /// clue available for manually resolving an Unreconciled row.
        /// </summary>
        [MaxLength(50)]
        public string? AccountReference { get; set; }

        public MpesaTransactionStatus Status { get; set; } = MpesaTransactionStatus.Pending;

        [MaxLength(500)]
        public string? ResultDescription { get; set; }

        public int? UnitsCredited { get; set; }

        [MaxLength(450)]
        public string? InitiatedByUserId { get; set; }

        /// <summary>Set when an Unreconciled row is manually matched to a company afterwards.</summary>
        [MaxLength(450)]
        public string? ReconciledByUserId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? CompletedAtUtc { get; set; }
    }
}
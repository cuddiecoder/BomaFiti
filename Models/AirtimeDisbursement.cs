using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BomaFiti.Models
{
    public enum AirtimeStatus
    {
        Pending = 1,
        /// <summary>Accepted by Advanta and queued. NOT confirmation the recipient received it.</summary>
        Queued = 2,
        Sent = 3,
        Failed = 4,
        PartiallySent = 5
    }

    /// <summary>
    /// One airtime disbursement run.
    ///
    /// WHY THIS IS RECORDED MORE CAREFULLY THAN AN SMS CAMPAIGN:
    /// Airtime moves real money - up to KSh 10,000 per recipient, up to 1,000
    /// recipients per request. A mistake here is a financial loss rather than
    /// a wasted message, so who initiated it, what was authorised, and what
    /// Advanta actually accepted are all recorded permanently.
    ///
    /// Note also that Advanta provides NO airtime balance endpoint. Unlike
    /// SMS, there is no way to check funds beforehand or reconcile afterward -
    /// this table is the only record either side of the transaction.
    /// </summary>
    public class AirtimeDisbursement
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }
        public Company Company { get; set; } = null!;

        [MaxLength(200)]
        public string? Name { get; set; }

        public AirtimeStatus Status { get; set; } = AirtimeStatus.Pending;

        public int RecipientCount { get; set; }

        /// <summary>Total face value requested, in KSh.</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalAmountKes { get; set; }

        /// <summary>
        /// Total actually accepted by Advanta, which can be less than
        /// requested when some recipients are rejected. The difference between
        /// this and TotalAmountKes is what did not go out.
        /// </summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal AcceptedAmountKes { get; set; }

        /// <summary>
        /// Sum of the per-recipient discounts Advanta reported. Recorded
        /// because it represents a real difference between face value and what
        /// this actually costs - without it, reconciling against a statement
        /// would show an unexplained gap.
        /// </summary>
        [Column(TypeName = "decimal(18,4)")]
        public decimal TotalDiscount { get; set; }

        public int AcceptedCount { get; set; }
        public int RejectedCount { get; set; }

        [MaxLength(1000)]
        public string? FailureReason { get; set; }

        /// <summary>Who authorised this. Not optional in practice - money moved because someone chose to move it.</summary>
        [MaxLength(450)]
        public string? CreatedByUserId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? SentAtUtc { get; set; }

        public ICollection<AirtimeRecipient> Recipients { get; set; } = new List<AirtimeRecipient>();
    }

    /// <summary>
    /// One recipient within a disbursement, with the outcome Advanta reported
    /// for them individually.
    /// </summary>
    public class AirtimeRecipient
    {
        public long Id { get; set; }

        public int AirtimeDisbursementId { get; set; }
        public AirtimeDisbursement Disbursement { get; set; } = null!;

        /// <summary>Denormalised for the same reason as SmsMessage - reports filter by company constantly.</summary>
        public int CompanyId { get; set; }

        [Required, MaxLength(20)]
        public string Mobile { get; set; } = string.Empty;

        [Column(TypeName = "decimal(18,2)")]
        public decimal AmountKes { get; set; }

        public bool Accepted { get; set; }

        /// <summary>Advanta's per-recipient code. 201 means queued for disbursal.</summary>
        public int? ResponseCode { get; set; }

        [MaxLength(500)]
        public string? ResponseMessage { get; set; }

        /// <summary>
        /// Advanta's own reference for this disbursement. The only handle
        /// available for querying or disputing an individual payment later.
        /// </summary>
        [MaxLength(100)]
        public string? RequestId { get; set; }

        [Column(TypeName = "decimal(10,4)")]
        public decimal? Discount { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
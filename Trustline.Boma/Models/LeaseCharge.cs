using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    public enum LeaseChargeStatus
    {
        Pending,   // waiting to be picked up by the next invoice
        Invoiced,  // already billed
        Waived     // cancelled by the landlord, never billed
    }

    /// <summary>
    /// A one-off charge (or credit) added to a lease between billing runs.
    /// Positive Amount = charge, negative Amount = credit/discount.
    /// </summary>
    public class LeaseCharge
    {
        public int Id { get; set; }

        public int LeaseId { get; set; }
        public Lease Lease { get; set; } = null!;

        // Optional link to a company-defined charge type, for reporting.
        public int? ChargeTypeId { get; set; }
        public ChargeType? ChargeType { get; set; }

        [Required, MaxLength(200)]
        public string Description { get; set; } = string.Empty;

        [Column(TypeName = "decimal(12,2)")]
        public decimal Amount { get; set; }

        public DateTime ChargeDate { get; set; } = DateTime.UtcNow;

        public LeaseChargeStatus Status { get; set; } = LeaseChargeStatus.Pending;

        public string? CreatedByUserId { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public int? InvoiceId { get; set; }
        public Invoice? Invoice { get; set; }
    }
}
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    // These numbers are stored in the database, and a unique index below refers
    // to Void = 3. Never reorder or renumber them.
    public enum InvoiceStatus
    {
        Issued = 0,
        PartiallyPaid = 1,
        Paid = 2,
        Void = 3
    }

    public class Invoice
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        public int LeaseId { get; set; }
        public Lease Lease { get; set; } = null!;

        [Required, MaxLength(30)]
        public string InvoiceNumber { get; set; } = string.Empty;

        public DateTime PeriodStart { get; set; }
        public DateTime PeriodEnd { get; set; }
        public DateTime IssuedDate { get; set; } = DateTime.UtcNow;
        public DateTime DueDate { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal RentAmount { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal WaterAmount { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal WaterPreviousReading { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal WaterCurrentReading { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal WaterUnits { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal WaterRate { get; set; }

        /// <summary>Usage month charged on this invoice; normally the month before PeriodStart.</summary>
        public DateTime? WaterUsageMonth { get; set; }

        public int? WaterBillId { get; set; }
        public WaterBill? WaterBill { get; set; }

        public bool WaterEstimated { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal ChargesAmount { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal TotalAmount { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal AmountPaid { get; set; }

        [NotMapped]
        public decimal BalanceDue => TotalAmount - AmountPaid;

        public InvoiceStatus Status { get; set; } = InvoiceStatus.Issued;

        public DateTime? VoidedAtUtc { get; set; }

        [MaxLength(300)]
        public string? VoidReason { get; set; }
        public string? VoidedByUserId { get; set; }

        // Null means the scheduler created it.
        public string? CreatedByUserId { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public ICollection<InvoiceLine> Lines { get; set; } = new List<InvoiceLine>();
    }
}

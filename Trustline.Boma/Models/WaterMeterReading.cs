using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    public class WaterMeterReading
    {
        public int Id { get; set; }

        public int UnitId { get; set; }
        public Unit Unit { get; set; } = null!;

        public DateTime ReadingDate { get; set; } = DateTime.UtcNow;

        public DateTime? MonthStart { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal PreviousReading { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal CurrentReading { get; set; }

        // Stored, not recomputed, so the figure on an issued invoice can never
        // change if someone edits readings later.
        [Column(TypeName = "decimal(12,2)")]
        public decimal UnitsConsumed { get; set; }

        // True when the meter was replaced: the new meter restarts near zero,
        // so consumption is the current reading itself, not current - previous.
        public bool MeterReset { get; set; }

        public bool IsEstimated { get; set; }

        // Set when consumption looks abnormal, for review before billing.
        public bool IsFlagged { get; set; }

        [MaxLength(300)]
        public string? Notes { get; set; }

        public string? CreatedByUserId { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public int? InvoiceId { get; set; }
        public Invoice? Invoice { get; set; }

        public WaterBill? WaterBill { get; set; }

        public ICollection<WaterMeterReadingAudit> AuditEntries { get; set; } = new System.Collections.Generic.List<WaterMeterReadingAudit>();
    }
}

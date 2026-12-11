using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    public sealed class WaterMeterReadingAudit
    {
        public long Id { get; set; }
        public int ReadingId { get; set; }
        public WaterMeterReading Reading { get; set; } = null!;
        [Column(TypeName = "decimal(12,2)")] public decimal PreviousCurrentReading { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal NewCurrentReading { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal PreviousUnitsConsumed { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal NewUnitsConsumed { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal PreviousPreviousReading { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal NewPreviousReading { get; set; }
        public bool PreviousMeterReset { get; set; }
        public bool NewMeterReset { get; set; }
        [Required, MaxLength(450)] public string ChangedByUserId { get; set; } = string.Empty;
        public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;
        [MaxLength(300)] public string? Reason { get; set; }
    }
}

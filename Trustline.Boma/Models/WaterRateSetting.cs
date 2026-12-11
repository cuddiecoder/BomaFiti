using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Boma.Models
{
    /// <summary>
    /// Effective-dated so a rate change never retroactively rewrites the
    /// math on an already-issued invoice — only future billing periods pick
    /// up a new rate.
    /// </summary>
    public class WaterRateSetting
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        public int? PropertyId { get; set; }
        public Property? Property { get; set; }

        [Range(0.01, 100000)]
        [Column(TypeName = "decimal(10,2)")]
        public decimal RatePerUnit { get; set; }

        public DateTime EffectiveFrom { get; set; } = DateTime.UtcNow;
        public DateTime? EffectiveTo { get; set; }
    }
}

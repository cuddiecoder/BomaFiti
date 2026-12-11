using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    public enum ChargeFrequency
    {
        Monthly,
        Quarterly,
        OneOff
    }

    /// <summary>
    /// Attaches a ChargeType to either an entire Property (applies to every
    /// unit in it) or to one specific Unit — exactly one of PropertyId /
    /// UnitId is set, never both, never neither.
    /// </summary>
    public class ChargeTypeAssignment
    {
        public int Id { get; set; }

        public int ChargeTypeId { get; set; }
        public ChargeType ChargeType { get; set; } = null!;

        public int? PropertyId { get; set; }
        public Property? Property { get; set; }

        public int? UnitId { get; set; }
        public Unit? Unit { get; set; }

        /// <summary>When set, this assignment applies only to this tenant's lease.</summary>
        public int? LeaseId { get; set; }
        public Lease? Lease { get; set; }

        /// <summary>Applies this recurring charge to every active lease in the company.</summary>
        public bool AppliesCompanyWide { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal Amount { get; set; }

        public ChargeFrequency Frequency { get; set; } = ChargeFrequency.Monthly;

        public bool IsActive { get; set; } = true;
    }
}

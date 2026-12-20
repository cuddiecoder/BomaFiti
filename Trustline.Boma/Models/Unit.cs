using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    public enum UnitStatus
    {
        Vacant,
        Occupied,
        UnderMaintenance
    }

    public class Unit
    {
        public int Id { get; set; }

        public int PropertyId { get; set; }
        public Property Property { get; set; } = null!;

        public int? BlockId { get; set; }
        public PropertyBlock? Block { get; set; }

        public int UnitTypeId { get; set; }
        public UnitType UnitType { get; set; } = null!;

        [Required, MaxLength(50)]
        public string UnitNumber { get; set; } = string.Empty; // e.g. "A1", "Ground Floor 3"

        // Overrides UnitType.DefaultRent when set — null means "use the type's default".
        [Column(TypeName = "decimal(12,2)")]
        public decimal? MonthlyRentOverride { get; set; }

        public UnitStatus Status { get; set; } = UnitStatus.Vacant;

        [MaxLength(50)]
        public string? AccountReference { get; set; }
    }
}

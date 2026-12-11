using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    public enum InvoiceLineType
    {
        Rent = 0,
        Water = 1,
        RecurringCharge = 2,
        ExtraCharge = 3
    }

    public class InvoiceLine
    {
        public int Id { get; set; }

        public int InvoiceId { get; set; }
        public Invoice Invoice { get; set; } = null!;

        public InvoiceLineType LineType { get; set; }

        [Required, MaxLength(200)]
        public string Description { get; set; } = string.Empty;

        // For water: units consumed.
        [Column(TypeName = "decimal(12,2)")]
        public decimal Quantity { get; set; } = 1;

        // For water: the rate per unit.
        [Column(TypeName = "decimal(12,2)")]
        public decimal UnitPrice { get; set; }

        // Stored, not recomputed. Credits are negative.
        [Column(TypeName = "decimal(12,2)")]
        public decimal Amount { get; set; }

        public int SortOrder { get; set; }
    }
}
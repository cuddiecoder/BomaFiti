using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    /// <summary>
    /// How much of one payment was applied to one invoice. An invoice's paid
    /// amount is the sum of its allocations from payments that are still Posted,
    /// so a reversal can never leave the totals wrong.
    /// </summary>
    public class PaymentAllocation
    {
        public int Id { get; set; }

        public int PaymentId { get; set; }
        public Payment Payment { get; set; } = null!;

        public int InvoiceId { get; set; }
        public Invoice Invoice { get; set; } = null!;

        [Column(TypeName = "decimal(12,2)")]
        public decimal Amount { get; set; }
    }
}

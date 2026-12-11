using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    public enum PaymentAllocationType { Combined = 0, Water = 1, RentAndCharges = 2 }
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

        public int? InvoiceId { get; set; }
        public Invoice? Invoice { get; set; }

        public int? WaterBillId { get; set; }
        public WaterBill? WaterBill { get; set; }

        public PaymentAllocationType Type { get; set; } = PaymentAllocationType.Combined;

        [Column(TypeName = "decimal(12,2)")]
        public decimal Amount { get; set; }
    }
}

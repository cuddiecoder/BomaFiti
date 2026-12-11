using System;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Shop.Models
{
    public enum StockMovementReason
    {
        /// <summary>Goods dispatched against a delivery note.</summary>
        Delivery = 1,

        /// <summary>New stock received in.</summary>
        Purchase = 2,

        /// <summary>Manual correction - a recount, damage, loss.</summary>
        Adjustment = 3,

        /// <summary>Goods came back from a customer.</summary>
        Return = 4
    }

    /// <summary>
    /// One change to a product's stock level.
    ///
    /// WHY A LOG rather than just mutating StockQuantity:
    /// Without it, "the system says 3 but I counted 5" is an unanswerable
    /// question. The quantity on a product is a running total; this table is
    /// the reasoning behind it, and the only way to find where a discrepancy
    /// entered.
    ///
    /// Append-only, like the SMS unit ledger. A correction is a new row with a
    /// reason, never an edit to an existing one - editing history is how a
    /// discrepancy gets hidden rather than explained.
    /// </summary>
    public class StockMovement
    {
        public long Id { get; set; }

        public int CompanyId { get; set; }

        public int ProductId { get; set; }
        public Product Product { get; set; } = null!;

        /// <summary>
        /// Negative for stock leaving, positive for stock arriving. Signed
        /// rather than paired with a direction flag, so summing the column
        /// gives the net movement without interpreting anything.
        /// </summary>
        public int Change { get; set; }

        /// <summary>
        /// The resulting level, recorded at the time. Lets a discrepancy be
        /// traced to the exact movement where the running total diverged from
        /// what was expected.
        /// </summary>
        public int QuantityAfter { get; set; }

        public StockMovementReason Reason { get; set; }

        /// <summary>The order this came from, where it came from one.</summary>
        public int? OrderId { get; set; }

        /// <summary>Delivery note or reference number, for tracing back to a document.</summary>
        [MaxLength(60)]
        public string? Reference { get; set; }

        [MaxLength(500)]
        public string? Notes { get; set; }

        [MaxLength(450)]
        public string? PerformedByUserId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
// Trustline.Boma/Models/DepositDeduction.cs
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    public enum DeductionType
    {
        FixedAmount,
        Percentage
    }

    /// <summary>
    /// One line item of damage/deduction against a deposit. Whether entered
    /// as a fixed KSh amount or a percentage, the actual KSh effect is
    /// resolved and stored in ComputedAmount at the moment it's recorded —
    /// so a later audit always shows exactly what was deducted, in money
    /// terms, regardless of how the person who entered it chose to think
    /// about it.
    /// </summary>
    public class DepositDeduction
    {
        public int Id { get; set; }

        public int DepositId { get; set; }
        public Deposit Deposit { get; set; } = null!;

        [Required, MaxLength(300)]
        public string Reason { get; set; } = string.Empty; // e.g. "Broken window, living room"

        public DeductionType Type { get; set; }

        // If Type = Percentage, this holds the percentage (0–100).
        // If Type = FixedAmount, this holds the same value as ComputedAmount.
        [Column(TypeName = "decimal(10,2)")]
        public decimal Value { get; set; }

        [Column(TypeName = "decimal(12,2)")]
        public decimal ComputedAmount { get; set; } // the resolved KSh effect, locked in

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public string? CreatedByUserId { get; set; }
    }
}
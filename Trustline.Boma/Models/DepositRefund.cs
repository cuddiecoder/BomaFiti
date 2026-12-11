// Trustline.Boma/Models/DepositRefund.cs
using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    public enum RefundMethod
    {
        Mpesa,
        Bank,
        Cash
    }

    public class DepositRefund
    {
        public int Id { get; set; }

        public int DepositId { get; set; }
        public Deposit Deposit { get; set; } = null!;

        [Column(TypeName = "decimal(12,2)")]
        public decimal AmountRefunded { get; set; }

        public RefundMethod Method { get; set; }

        public DateTime RefundedAtUtc { get; set; } = DateTime.UtcNow;
        public string? ProcessedByUserId { get; set; }
        public string? TransactionReference { get; set; } // M-Pesa code, bank ref, etc.
    }
}
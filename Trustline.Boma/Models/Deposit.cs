// Trustline.Boma/Models/Deposit.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    public enum DepositStatus
    {
        Held,              // paid at move-in, nothing processed yet
        PartiallyRefunded,
        FullyRefunded,
        Forfeited,         // refund came to zero after deductions
        Owing              // deductions exceeded the deposit — tenant owes the excess
    }

    public class Deposit
    {
        public int Id { get; set; }

        public int LeaseId { get; set; }
        public Lease Lease { get; set; } = null!;

        [Column(TypeName = "decimal(12,2)")]
        public decimal AmountPaid { get; set; }

        public DateTime PaidDate { get; set; } = DateTime.UtcNow;

        public DepositStatus Status { get; set; } = DepositStatus.Held;

        public ICollection<DepositDeduction> Deductions { get; set; } = new List<DepositDeduction>();
        public DepositRefund? Refund { get; set; }
    }
}
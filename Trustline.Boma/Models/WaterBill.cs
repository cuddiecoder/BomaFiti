using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;

namespace Trustline.Boma.Models;

/// <summary>A frozen monthly water receivable, independent of the later rent invoice.</summary>
public class WaterBill
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int LeaseId { get; set; }
    public Lease Lease { get; set; } = null!;
    public int ReadingId { get; set; }
    public WaterMeterReading Reading { get; set; } = null!;
    public DateTime UsageMonth { get; set; }
    public DateTime IssuedAtUtc { get; set; } = DateTime.UtcNow;
    [Column(TypeName = "decimal(12,2)")] public decimal Units { get; set; }
    [Column(TypeName = "decimal(12,2)")] public decimal Rate { get; set; }
    [Column(TypeName = "decimal(12,2)")] public decimal Amount { get; set; }
    public ICollection<PaymentAllocation> Allocations { get; set; } = new List<PaymentAllocation>();
    [NotMapped] public decimal Paid => Allocations.Where(a => a.Payment.Status == PaymentStatus.Posted).Sum(a => a.Amount);
    [NotMapped] public decimal BalanceDue => Math.Max(0, Amount - Paid);
}

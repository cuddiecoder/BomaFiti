using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models;

public enum SubscriptionInvoiceStatus
{
    Unpaid = 1,
    PartiallyPaid = 2,
    Paid = 3,
    Overdue = 4
}

/// <summary>A point-in-time snapshot of a landlord company's subscription charge.</summary>
public sealed class CompanySubscriptionInvoice
{
    public int Id { get; set; }
    public int CompanySubscriptionId { get; set; }
    public CompanySubscription Subscription { get; set; } = null!;
    public int CompanyId { get; set; }
    public DateTime PeriodStartUtc { get; set; }
    public DateTime PeriodEndUtc { get; set; }
    public DateTime IssuedAtUtc { get; set; }
    public DateTime DueAtUtc { get; set; }
    public decimal Amount { get; set; }
    public decimal AmountPaid { get; set; }
    public ICollection<CompanySubscriptionPayment> Payments { get; set; } = new List<CompanySubscriptionPayment>();
}

public sealed class CompanySubscriptionPayment
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public CompanySubscriptionInvoice Invoice { get; set; } = null!;
    public decimal Amount { get; set; }
    public DateTime PaidAtUtc { get; set; }
    [MaxLength(100)] public string? Reference { get; set; }
    [MaxLength(500)] public string? Notes { get; set; }
    [MaxLength(450)] public string? RecordedByUserId { get; set; }
}

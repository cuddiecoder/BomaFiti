using System;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models;

public enum SubscriptionBillingMode
{
    FixedMonthly = 1,
    PerProperty = 2,
    PerUnit = 3,
    PercentageOfCollectedRent = 4
}

/// <summary>One company-specific subscription rate for the BomaFiti SaaS platform.</summary>
public sealed class CompanySubscription
{
    public int Id { get; set; }

    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;

    public SubscriptionBillingMode BillingMode { get; set; } = SubscriptionBillingMode.FixedMonthly;

    /// <summary>KES amount for fixed/property/unit modes, or percentage points for collected rent mode.</summary>
    [Range(typeof(decimal), "0", "99999999.9999")]
    public decimal Rate { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Invoice period length in months; currently configurable from one to twelve.</summary>
    public int BillingCycleMonths { get; set; } = 1;

    /// <summary>Creates subscription invoices on the configured cycle. It does not debit a bank or M-Pesa account.</summary>
    public bool AutomaticBillingEnabled { get; set; }

    public DateTime? NextBillingAtUtc { get; set; }

    public bool AutoDisconnectEnabled { get; set; }

    public int DisconnectAfterUnpaidMonths { get; set; } = 2;

    /// <summary>Set only when the non-payment rule disconnected this company.</summary>
    public DateTime? AutoDisconnectedAtUtc { get; set; }

    /// <summary>Per-unit pricing counts every unit in an active property, including vacant and maintenance units.</summary>
    public DateTime EffectiveFromUtc { get; set; } = DateTime.UtcNow;

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

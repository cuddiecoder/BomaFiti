using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models;

public sealed class CompanyBillingSettingsViewModel
{
    public int CompanyId { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public bool CompanyIsActive { get; set; }
    public bool HasSubscription { get; set; }

    [Display(Name = "Billing mode")]
    [EnumDataType(typeof(SubscriptionBillingMode))]
    public SubscriptionBillingMode BillingMode { get; set; } = SubscriptionBillingMode.FixedMonthly;

    [Display(Name = "Rate")]
    [Range(typeof(decimal), "0", "99999999.9999")]
    public decimal Rate { get; set; }

    [Display(Name = "Subscription active")]
    public bool IsActive { get; set; } = true;

    [Range(1, 12)]
    [Display(Name = "Billing cycle (months)")]
    public int BillingCycleMonths { get; set; } = 1;
    [Display(Name = "Automatically generate subscription invoices")]
    public bool AutomaticBillingEnabled { get; set; }

    [Display(Name = "Automatically disconnect for non-payment")]
    public bool AutoDisconnectEnabled { get; set; }

    [Range(1, 12)]
    [Display(Name = "Unpaid months before disconnection")]
    public int DisconnectAfterUnpaidMonths { get; set; } = 2;

    public DateTime? NextBillingAtUtc { get; set; }

    [Display(Name = "Internal notes")]
    [MaxLength(1000)]
    public string? Notes { get; set; }
}

public sealed class CompanyBillingItemViewModel
{
    public int CompanyId { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public bool CompanyIsActive { get; set; }
    public bool HasSubscription { get; set; }
    public bool SubscriptionIsActive { get; set; }
    public SubscriptionBillingMode? BillingMode { get; set; }
    public decimal Rate { get; set; }
    public int ActiveProperties { get; set; }
    public int Units { get; set; }
    public int OccupiedUnits { get; set; }
    public decimal CollectedRentThisMonth { get; set; }
    public decimal ChargeThisMonth { get; set; }
    public string ChargeLabel { get; set; } = string.Empty;
    public string InvoiceStatus { get; set; } = "Not invoiced";
    public int BillingCycleMonths { get; set; } = 1;
    public bool AutomaticBillingEnabled { get; set; }
    public DateTime? NextBillingAtUtc { get; set; }
    public decimal OutstandingSubscriptionBalance { get; set; }
    public int? LatestInvoiceId { get; set; }
    public bool IsDisconnected { get; set; }
}

public sealed class CompanyBillingIndexViewModel
{
    public DateTime PeriodStartUtc { get; set; }
    public int TotalCompanies { get; set; }
    public int ConfiguredCompanies { get; set; }
    public decimal FixedChargesThisMonth { get; set; }
    public decimal RevenueShareAccruedThisMonth { get; set; }
    public decimal SubscriptionBalanceDue { get; set; }
    public int PaidCompanies { get; set; }
    public int PartiallyPaidCompanies { get; set; }
    public int OverdueCompanies { get; set; }
    public int DisconnectedCompanies { get; set; }
    public int UnpaidCompanies { get; set; }
    public List<CompanyBillingItemViewModel> Companies { get; set; } = new();
}

public sealed class RecordSubscriptionPaymentViewModel
{
    public int InvoiceId { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public decimal InvoiceAmount { get; set; }
    public decimal AmountPaid { get; set; }

    [Range(typeof(decimal), "0.01", "999999999.99")]
    public decimal Amount { get; set; }

    [MaxLength(100)]
    public string? Reference { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }
}

using System.ComponentModel.DataAnnotations;
using Trustline.Boma.Models;

namespace BomaFiti.Models;

public sealed class LeaseBillingSetupViewModel
{
    public int LeaseId { get; set; }
    public string TenantName { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public string UnitNumber { get; set; } = string.Empty;
    public bool BillRent { get; set; } = true;
    public bool BillWater { get; set; } = true;
    public List<LeaseBillingChargeOption> Charges { get; set; } = new();
}

public sealed class LeaseBillingChargeOption
{
    public int ChargeTypeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    [Range(0, 100000000)] public decimal Amount { get; set; }
    public ChargeFrequency Frequency { get; set; } = ChargeFrequency.Monthly;
    public DateTime? EffectiveFrom { get; set; }
    public DateTime? EffectiveTo { get; set; }
    public string? AppliedFrom { get; set; }
}

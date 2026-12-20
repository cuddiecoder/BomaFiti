using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models;

public sealed class SelectedSmsViewModel
{
    public string RecipientType { get; set; } = "Tenants";
    public string TenantStatus { get; set; } = "Active";
    public int? PropertyId { get; set; }
    public string? Search { get; set; }
    public bool HasArrears { get; set; }
    public List<string> SelectedRecipientKeys { get; set; } = new();
    [Required, MaxLength(2000)] public string Message { get; set; } = string.Empty;
    [MaxLength(200)] public string? CampaignName { get; set; }
    public List<SelectedSmsRecipient> Recipients { get; set; } = new();
    public List<SelectedSmsProperty> Properties { get; set; } = new();
    public decimal CurrentBalance { get; set; }
    public string? SenderId { get; set; }
}

public sealed class SelectedSmsRecipient
{
    public int Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Mobile { get; set; } = string.Empty;
    public string? HouseNumber { get; set; }
    public decimal Balance { get; set; }
    public string Status { get; set; } = string.Empty;
}

public sealed class SelectedSmsProperty
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

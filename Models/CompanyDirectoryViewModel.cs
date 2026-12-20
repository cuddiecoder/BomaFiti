namespace BomaFiti.Models;

public sealed class CompanyDirectoryViewModel
{
    public string? Query { get; set; }
    public string? StatusFilter { get; set; }
    public string? BillingCycleFilter { get; set; }
    public string? BillingModeFilter { get; set; }
    public List<CompanyDirectoryItem> Companies { get; set; } = new();
    public List<CompanyDirectoryItem> SearchIndex { get; set; } = new();
}

public sealed class CompanyDirectoryItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? OwnerName { get; set; }
    public string? OwnerEmail { get; set; }
    public string? OwnerPhone { get; set; }
    public int UserCount { get; set; }
    public bool IsActive { get; set; }
    public CompanyAccountStatus AccountStatus { get; set; }
    public string? StatusReason { get; set; }
    public bool HasSubscription { get; set; }
    public bool SubscriptionActive { get; set; }
    public int? BillingCycleMonths { get; set; }
    public SubscriptionBillingMode? BillingMode { get; set; }
}

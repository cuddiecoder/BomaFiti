using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models;

public sealed class PlatformCommunicationViewModel
{
    public List<int> SelectedCompanyIds { get; set; } = new();

    [Required]
    public string RecipientType { get; set; } = "Landlords";

    [Required, StringLength(1600, ErrorMessage = "Keep the message within 1,600 characters.")]
    public string Message { get; set; } = string.Empty;

    [StringLength(200)]
    public string? CampaignName { get; set; }

    public List<PlatformCommunicationCompanyOption> Companies { get; set; } = new();
}

public sealed class PlatformCommunicationCompanyOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int OwnerCount { get; set; }
    public int StaffCount { get; set; }
    public int MissingPhoneCount { get; set; }
}

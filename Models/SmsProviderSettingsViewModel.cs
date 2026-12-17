using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models;

public sealed class SmsProviderSettingsViewModel
{
    [Required, MaxLength(200), Url]
    [Display(Name = "Advanta gateway URL")]
    public string BaseUrl { get; set; } = string.Empty;

    [MaxLength(20)] public string? SenderId { get; set; }
    [MaxLength(100)] public string? PartnerId { get; set; }
    [MaxLength(500), DataType(DataType.Password)] public string? ApiKey { get; set; }
    public bool HasApiKey { get; set; }
    public bool ClearApiKey { get; set; }
    public bool IsActive { get; set; } = true;
}

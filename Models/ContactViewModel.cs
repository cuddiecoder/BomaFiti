using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models;

public sealed class WebsiteContactViewModel
{
    [Required, StringLength(120)]
    public string Name { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(254)]
    public string Email { get; set; } = string.Empty;

    [Required, StringLength(40)]
    public string InquiryType { get; set; } = "demo";

    [StringLength(160)]
    public string? Company { get; set; }

    [Phone, StringLength(40)]
    public string? Phone { get; set; }

    [StringLength(80)]
    public string? PortfolioSize { get; set; }

    [Required, StringLength(3000, MinimumLength = 10)]
    public string Message { get; set; } = string.Empty;

    public bool? Submitted { get; set; }
}

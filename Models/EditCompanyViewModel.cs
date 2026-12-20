using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public sealed class EditCompanyOwnerViewModel
    {
        public int CompanyId { get; set; }
        public string UserId { get; set; } = string.Empty;

        [Required, MaxLength(150)]
        [Display(Name = "Full name")]
        public string FullName { get; set; } = string.Empty;

        [Required, EmailAddress, MaxLength(200)]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "A phone number is required for SMS communications."), Phone, MaxLength(32)]
        [Display(Name = "Phone number")]
        public string? PhoneNumber { get; set; }

        [MaxLength(100)]
        [Display(Name = "Job title / role")]
        public string? JobTitle { get; set; }
    }

    public class EditCompanyViewModel
    {
        [Required, MaxLength(200)]
        [Display(Name = "Company name")]
        public string Name { get; set; } = string.Empty;

        [Display(Name = "Logo URL")]
        public string? LogoUrl { get; set; }

        // Slug is deliberately NOT editable here - it's used as a stable
        // internal identifier elsewhere and changing it after the fact
        // is a bigger, separate decision than a simple settings edit.
        public string Slug { get; set; } = string.Empty;
    }
}

using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public class OnboardingViewModel
    {
        [Required, MaxLength(200)]
        [Display(Name = "Company name")]
        public string CompanyName { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        [RegularExpression("^[a-z0-9-]+$", ErrorMessage = "Lowercase letters, numbers, and hyphens only.")]
        [Display(Name = "Slug (e.g. acmecorp)")]
        public string Slug { get; set; } = string.Empty;

        [Required, MaxLength(150)]
        [Display(Name = "Admin full name")]
        public string AdminFullName { get; set; } = string.Empty;

        [Required, EmailAddress]
        [Display(Name = "Admin email")]
        public string AdminEmail { get; set; } = string.Empty;

        public List<int> SelectedModuleIds { get; set; } = new();

        // Populated by the controller when showing the form — not submitted by the user
        public List<AppModule>? AvailableModules { get; set; }
    }
}
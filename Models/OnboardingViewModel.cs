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

        [Required, MaxLength(500)]
        [Display(Name = "Company address")]
        public string Address { get; set; } = string.Empty;

        [Required, MaxLength(150)]
        [Display(Name = "Admin full name")]
        public string AdminFullName { get; set; } = string.Empty;

        [Required, EmailAddress]
        [Display(Name = "Admin email")]
        public string AdminEmail { get; set; } = string.Empty;

        [Required(ErrorMessage = "A phone number is required for SMS communications."), StringLength(32), Phone]
        [Display(Name = "Admin phone number")]
        public string PhoneNumber { get; set; } = string.Empty;

        [Display(Name = "Generate a temporary password")]
        public bool GenerateTemporaryPassword { get; set; } = true;

        [MinLength(12, ErrorMessage = "Use at least 12 characters.")]
        [MaxLength(128)]
        [DataType(DataType.Password)]
        [Display(Name = "Initial password")]
        public string? Password { get; set; }

        [DataType(DataType.Password)]
        [Compare(nameof(Password), ErrorMessage = "The passwords do not match.")]
        [Display(Name = "Confirm password")]
        public string? ConfirmPassword { get; set; }

        // Populated by the controller when showing the form — not submitted by the user
    }
}

using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public class StaffCreateViewModel
    {
        [Required(ErrorMessage = "Full name is required.")]
        [MaxLength(150)]
        [Display(Name = "Full name")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "An email address is required.")]
        [EmailAddress]
        [MaxLength(200)]
        [Display(Name = "Email")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "A phone number is required for SMS communications."), Phone, MaxLength(32)]
        [Display(Name = "Phone number")]
        public string? PhoneNumber { get; set; }

        [MaxLength(100)]
        [Display(Name = "Job title / role")]
        public string? JobTitle { get; set; }

        /// <summary>Ticked boxes as "module:area:read" / "module:area:write".</summary>
        public List<string> Grants { get; set; } = new();
    }

    public class StaffAccessViewModel
    {
        public string UserId { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public List<string> Grants { get; set; } = new();
    }

    public sealed class PlatformStaffEditViewModel
    {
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
}

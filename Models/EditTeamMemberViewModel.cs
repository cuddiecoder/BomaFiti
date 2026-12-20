using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public class EditTeamMemberViewModel
    {
        public string UserId { get; set; } = string.Empty;

        [Required, MaxLength(150)]
        [Display(Name = "Full name")]
        public string FullName { get; set; } = string.Empty;

        [Required, EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "A phone number is required for SMS communications."), Phone, StringLength(32)]
        [Display(Name = "Phone number")]
        public string? PhoneNumber { get; set; }

        [StringLength(100)]
        [Display(Name = "Job title / role")]
        public string? JobTitle { get; set; }

        public bool AllPropertiesAccess { get; set; }
        public System.Collections.Generic.List<int> SelectedPropertyIds { get; set; } = new();
        public System.Collections.Generic.List<StaffPropertyOption> AvailableProperties { get; set; } = new();
    }
}

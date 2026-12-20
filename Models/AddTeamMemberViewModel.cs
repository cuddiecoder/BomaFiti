using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public class AddTeamMemberViewModel
    {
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

        public List<int> SelectedModuleIds { get; set; } = new();

        public List<AppModule>? AvailableModules { get; set; }

        /// <summary>Ticked boxes from the permission matrix, as "module:area:read" / "module:area:write".</summary>
        public List<string> Grants { get; set; } = new();

        public bool AllPropertiesAccess { get; set; }
        public List<int> SelectedPropertyIds { get; set; } = new();
        public List<StaffPropertyOption> AvailableProperties { get; set; } = new();
    }

    public sealed class StaffPropertyOption
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }
}

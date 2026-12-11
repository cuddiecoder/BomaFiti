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

        [Phone]
        [Display(Name = "Phone number")]
        public string? PhoneNumber { get; set; }

        public List<int> SelectedModuleIds { get; set; } = new();

        public List<AppModule>? AvailableModules { get; set; }

        /// <summary>Ticked boxes from the permission matrix, as "module:area:read" / "module:area:write".</summary>
        public List<string> Grants { get; set; } = new();
    }
}
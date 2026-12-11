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

        [Phone]
        [Display(Name = "Phone number")]
        public string? PhoneNumber { get; set; }
    }
}
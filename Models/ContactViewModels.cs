using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public class ContactViewModel
    {
        public int Id { get; set; }

        [Required, MaxLength(150)]
        [Display(Name = "Name")]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "A phone number is required.")]
        [MaxLength(20)]
        [Display(Name = "Phone number")]
        public string Mobile { get; set; } = string.Empty;

        [EmailAddress, MaxLength(200)]
        [Display(Name = "Email (optional)")]
        public string? Email { get; set; }

        [MaxLength(500)]
        [Display(Name = "Notes (optional)")]
        public string? Notes { get; set; }

        /// <summary>Groups this contact belongs to. Many-to-many.</summary>
        public List<int> SelectedGroupIds { get; set; } = new();

        public List<ContactGroup>? AvailableGroups { get; set; }
    }

    public class ContactGroupViewModel
    {
        public int Id { get; set; }

        [Required, MaxLength(150)]
        [Display(Name = "Group name")]
        public string Name { get; set; } = string.Empty;

        [MaxLength(500)]
        [Display(Name = "Description (optional)")]
        public string? Description { get; set; }
    }

    /// <summary>
    /// Result of a CSV import, reported back to the user.
    ///
    /// Failures are itemised rather than counted, because "12 rows failed"
    /// gives someone no way to fix a 500-row file - they need to know which
    /// rows and why.
    /// </summary>
    public class ImportResultViewModel
    {
        public int Imported { get; set; }
        public int Updated { get; set; }
        public int Skipped { get; set; }
        public List<string> Errors { get; set; } = new();
        public string? GroupName { get; set; }
    }
}
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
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
using System;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public class PlatformSettingsViewModel
    {
        [Required(ErrorMessage = "The Advanta base URL is required.")]
        [MaxLength(200)]
        [Display(Name = "Advanta base URL")]
        public string AdvantaBaseUrl { get; set; } = string.Empty;

        [Required(ErrorMessage = "The reseller API key is required.")]
        [MaxLength(500)]
        [Display(Name = "Reseller API key")]
        public string AdvantaApiKey { get; set; } = string.Empty;

        [Required(ErrorMessage = "The reseller Partner ID is required.")]
        [MaxLength(100)]
        [Display(Name = "Reseller Partner ID")]
        public string AdvantaPartnerId { get; set; } = string.Empty;

        [MaxLength(20)]
        [Display(Name = "Boma Fiti sender ID")]
        public string? AdvantaSenderId { get; set; }

        // ---- Airtime (separate credentials - App-Key/App-Token headers,
        // not apikey/partnerID like SMS above) ----

        [MaxLength(200)]
        [Display(Name = "Airtime App-Key")]
        public string? AirtimeAppKey { get; set; }

        [MaxLength(200)]
        [Display(Name = "Airtime App-Token")]
        public string? AirtimeAppToken { get; set; }

        [Required]
        [Range(0.0001, 100, ErrorMessage = "Cost rate must be greater than zero.")]
        [Display(Name = "Cost rate (KSh per unit)")]
        public decimal CostRatePerUnit { get; set; } = 0.20m;

        // ---- Display only; never posted ----
        public decimal? ParentBalance { get; set; }
        public DateTime? ParentBalanceCheckedAtUtc { get; set; }
    }
}
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public class SendAirtimeViewModel
    {
        [Required(ErrorMessage = "Enter at least one recipient and amount.")]
        [Display(Name = "Recipients and amounts")]
        public string Recipients { get; set; } = string.Empty;

        [MaxLength(200)]
        [Display(Name = "Reference (optional)")]
        public string? Name { get; set; }

        /// <summary>
        /// The total the user typed to confirm.
        ///
        /// This exists because airtime moves real money. A mistyped amount or
        /// an extra zero in the recipient list is a financial loss, not a
        /// wasted message - so the total must be read and re-entered rather
        /// than acknowledged with a click nobody reads. Compared server-side
        /// against the parsed total, so disabling the JavaScript does not
        /// bypass it.
        /// </summary>
        [Display(Name = "Confirm total")]
        public decimal? ConfirmedTotal { get; set; }

        // ---- Display only ----
        public bool AirtimeEnabled { get; set; }
        public bool CredentialsConfigured { get; set; }
    }
}
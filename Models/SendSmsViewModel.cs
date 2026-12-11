using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    /// <summary>
    /// Backs both the single-send and bulk-send forms. One model rather than
    /// two, because the only real difference is how many recipients the user
    /// supplies - splitting them would duplicate validation for no benefit.
    /// </summary>
    public class SendSmsViewModel
    {
        /// <summary>
        /// Raw recipient input exactly as typed or pasted. Deliberately a
        /// free-text blob rather than a structured list: users paste from
        /// spreadsheets and WhatsApp in every conceivable format, and
        /// PhoneNumberNormalizer is responsible for making sense of it.
        /// </summary>
        [Required(ErrorMessage = "Enter at least one recipient.")]
        [Display(Name = "Recipients")]
        public string Recipients { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter a message.")]
        [Display(Name = "Message")]
        public string Message { get; set; } = string.Empty;

        /// <summary>Optional label so the campaign is identifiable in the outbox later.</summary>
        [MaxLength(200)]
        [Display(Name = "Campaign name (optional)")]
        public string? CampaignName { get; set; }

        // ---- Populated by the controller for display; never posted ----

        public decimal CurrentBalance { get; set; }
        public string? SenderId { get; set; }
    }
}
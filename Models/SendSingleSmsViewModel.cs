using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    /// <summary>
    /// Single-recipient send. Deliberately separate from the bulk model even
    /// though both end up calling the same service, because the validation
    /// differs meaningfully: a single send takes one number in a normal text
    /// input and can validate it strictly, whereas bulk accepts a messy
    /// pasted blob where some invalid entries are expected and skipped.
    ///
    /// Merging them would mean the stricter rule could not be applied to the
    /// single case without breaking the lenient one.
    /// </summary>
    public class SendSingleSmsViewModel
    {
        [Required(ErrorMessage = "Enter a phone number.")]
        [Display(Name = "Phone number")]
        public string Mobile { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter a message.")]
        [Display(Name = "Message")]
        public string Message { get; set; } = string.Empty;

        // ---- Populated by the controller for display; never posted ----
        public decimal CurrentBalance { get; set; }
        public string? SenderId { get; set; }
    }
}
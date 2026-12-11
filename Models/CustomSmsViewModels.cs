using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    /// <summary>
    /// A parsed spreadsheet held in session between the upload step and the
    /// compose step.
    ///
    /// WHY SESSION: this data is genuinely transient - it exists only for the
    /// few minutes between uploading a file and sending from it. Persisting
    /// it would mean storing client contact data indefinitely for no benefit,
    /// and needing a cleanup story for abandoned uploads.
    ///
    /// The trade-off is that an app restart or session timeout loses it and
    /// the user re-uploads. Acceptable for a step measured in minutes.
    /// </summary>
    public class CustomSmsUpload
    {
        public string FileName { get; set; } = string.Empty;

        /// <summary>Column headers, in file order. These become the placeholders.</summary>
        public List<string> Headers { get; set; } = new();

        /// <summary>
        /// Row values, aligned to Headers by index. Stored as strings
        /// throughout - no type inference - because a phone number, an order
        /// reference and an amount are all just text to be substituted, and
        /// guessing types is how "4,344" or a leading zero gets mangled.
        /// </summary>
        public List<List<string>> Rows { get; set; } = new();

        public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class CustomSmsComposeViewModel
    {
        public string FileName { get; set; } = string.Empty;
        public List<string> Headers { get; set; } = new();
        public List<List<string>> PreviewRows { get; set; } = new();
        public int TotalRows { get; set; }

        [Required(ErrorMessage = "Choose which column holds the phone number.")]
        [Display(Name = "Mobile number column")]
        public string? MobileColumn { get; set; }

        [Required(ErrorMessage = "Enter a message.")]
        [Display(Name = "Message")]
        public string Message { get; set; } = string.Empty;

        [MaxLength(200)]
        [Display(Name = "Campaign name (optional)")]
        public string? CampaignName { get; set; }

        // ---- Display only ----
        public decimal CurrentBalance { get; set; }
        public string? SenderId { get; set; }
    }
}
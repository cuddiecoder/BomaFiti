using System;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Shop.Models
{
    /// <summary>
    /// An enquiry submitted through the public contact form.
    ///
    /// Lives in the shared library alongside the shop entities rather than in
    /// TrustlineWeb, so both applications can reach it - the site writes
    /// submissions, and TrustlineApp will want to read them into an admin
    /// inbox rather than leaving enquiries visible only in the database.
    ///
    /// NOTE: this previously had its own DbContext in TrustlineWeb pointed at
    /// a SQL Server connection string with blank credentials, meaning every
    /// submission since the form went live has failed silently. Moving it here
    /// is what fixes that.
    /// </summary>
    public class ContactSubmission
    {
        public int Id { get; set; }

        [Required, MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        [Required, MaxLength(200)]
        public string Email { get; set; } = string.Empty;

        [MaxLength(30)]
        public string? Phone { get; set; }

        [MaxLength(200)]
        public string? Organisation { get; set; }

        [Required]
        public string Message { get; set; } = string.Empty;

        /// <summary>
        /// Whether the notification email has gone out.
        ///
        /// Separate from the record itself deliberately: the enquiry is saved
        /// BEFORE any attempt to email anyone, so a mail failure loses the
        /// notification but never the enquiry. The original PHP mail() call
        /// had no such separation - if the send failed, the enquiry was simply
        /// gone.
        /// </summary>
        public bool NotificationSent { get; set; }

        /// <summary>
        /// Marked once someone has dealt with it. A plain flag rather than a
        /// status enum, because an enquiry is either answered or it is not -
        /// anything more elaborate would be inventing a workflow nobody asked
        /// for.
        /// </summary>
        public bool IsHandled { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
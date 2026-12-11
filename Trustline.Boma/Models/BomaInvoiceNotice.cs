using System;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Boma.Models
{
    public enum BomaNoticeChannel
    {
        Sms = 0,
        Email = 1,
        WhatsApp = 2
    }

    public enum BomaNoticeStatus
    {
        Pending = 0,
        Sent = 1,
        Failed = 2,
        Skipped = 3
    }

    /// <summary>
    /// One row per invoice per channel. The unique index prevents a retry or a
    /// second billing run from sending the same invoice twice.
    /// </summary>
    public class BomaInvoiceNotice
    {
        public int Id { get; set; }

        public int InvoiceId { get; set; }
        public Invoice Invoice { get; set; } = null!;

        public BomaNoticeChannel Channel { get; set; }

        [MaxLength(200)]
        public string? Recipient { get; set; }

        public BomaNoticeStatus Status { get; set; } = BomaNoticeStatus.Pending;

        public int Attempts { get; set; }

        public DateTime? SentAtUtc { get; set; }

        [MaxLength(500)]
        public string? Error { get; set; }

        [MaxLength(100)]
        public string? ProviderReference { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}

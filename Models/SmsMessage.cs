using System;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    /// <summary>
    /// Delivery state of one message to one recipient.
    ///
    /// Note the important distinction between Sent and Delivered: the gateway
    /// ACCEPTING a message says nothing about whether the handset received it.
    /// A phone that is off, out of coverage, or no longer in service will
    /// produce an accepted send that never gets delivered. Conflating the two
    /// would make delivery reports meaningless.
    /// </summary>
    public enum SmsDeliveryStatus
    {
        /// <summary>Created but not yet submitted to the gateway.</summary>
        Pending = 1,

        /// <summary>Gateway accepted it. Says nothing yet about handset delivery.</summary>
        Sent = 2,

        /// <summary>Confirmed delivered to the handset, via delivery report.</summary>
        Delivered = 3,

        /// <summary>Gateway rejected this recipient outright - never left the platform.</summary>
        Rejected = 4,

        /// <summary>Accepted by the gateway but delivery ultimately failed.</summary>
        Failed = 5
    }

    /// <summary>
    /// One message to one recipient - the finest-grained record in the module.
    ///
    /// One row per recipient rather than a comma-separated list on the
    /// campaign, because each recipient has its own gateway message ID, its
    /// own accept/reject outcome, and its own eventual delivery status. Those
    /// cannot be tracked without a row each, and delivery reports arrive
    /// per-message.
    /// </summary>
    public class SmsMessage
    {
        public long Id { get; set; }

        public int SmsCampaignId { get; set; }
        public SmsCampaign Campaign { get; set; } = null!;

        /// <summary>
        /// Denormalised from the campaign deliberately. Outbox and report
        /// queries filter by company constantly, and carrying CompanyId here
        /// avoids a join on what will become the largest table in the system.
        /// </summary>
        public int CompanyId { get; set; }

        /// <summary>Recipient in canonical 254XXXXXXXXX form.</summary>
        [Required, MaxLength(20)]
        public string Mobile { get; set; } = string.Empty;

        /// <summary>Rendered recipient text, retained so failed personalized sends can be retried accurately.</summary>
        [MaxLength(2000)]
        public string? MessageBody { get; set; }

        public SmsDeliveryStatus Status { get; set; } = SmsDeliveryStatus.Pending;

        /// <summary>
        /// Advanta's message ID for this recipient. Null when the recipient
        /// was rejected. This is the key delivery reports are matched on, so
        /// it is indexed.
        /// </summary>
        [MaxLength(100)]
        public string? GatewayMessageId { get; set; }

        /// <summary>Advanta's numeric response code for this recipient.</summary>
        public int? ResponseCode { get; set; }

        /// <summary>Human-readable outcome from the gateway, kept verbatim for support queries.</summary>
        [MaxLength(500)]
        public string? ResponseDescription { get; set; }

        /// <summary>Mobile network the recipient is on, where the gateway reports it.</summary>
        public int? NetworkId { get; set; }

        public DateTime? SentAtUtc { get; set; }

        /// <summary>When a delivery report confirmed final status.</summary>
        public DateTime? DeliveredAtUtc { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}

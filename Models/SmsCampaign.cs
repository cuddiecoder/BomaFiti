using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BomaFiti.Models
{
    /// <summary>
    /// How a campaign was created. Recorded so reporting can distinguish a
    /// one-off single send from a genuine bulk campaign without inferring it
    /// from recipient count.
    /// </summary>
    public enum SmsCampaignType
    {
        Single = 1,
        Bulk = 2,
        Group = 3,
        Custom = 4
    }

    /// <summary>
    /// Lifecycle of a campaign. Deliberately explicit rather than a pair of
    /// booleans, so an impossible state (e.g. "sent AND failed") cannot be
    /// represented at all.
    /// </summary>
    public enum SmsCampaignStatus
    {
        /// <summary>Created but not yet dispatched.</summary>
        Draft = 1,

        /// <summary>Queued for a future send time.</summary>
        Scheduled = 2,

        /// <summary>Currently dispatching to the gateway.</summary>
        Sending = 3,

        /// <summary>Every recipient was accepted by the gateway.</summary>
        Sent = 4,

        /// <summary>Some recipients accepted, some rejected. See SmsMessage rows for detail.</summary>
        PartiallySent = 5,

        /// <summary>Nothing was sent - gateway refused the request outright.</summary>
        Failed = 6
    }

    /// <summary>
    /// One send operation: a message body dispatched to a set of recipients.
    ///
    /// A campaign is the UNIT OF BILLING. Units are reserved when it is
    /// dispatched and the resulting UnitTransaction links back here, so any
    /// charge on a company's ledger can be traced to exactly what was sent,
    /// to whom, by whom, and when.
    ///
    /// Note that even a "send single SMS" creates a campaign with one
    /// recipient. Modelling single and bulk sends identically means the
    /// billing and reporting paths have no special cases - the difference
    /// is purely in the UI that creates it.
    /// </summary>
    public class SmsCampaign
    {
        public int Id { get; set; }

        /// <summary>
        /// Scoped to a company, not just an SmsAccount, so that tenant
        /// isolation can be enforced with the same CompanyId check used
        /// everywhere else in the platform.
        /// </summary>
        public int CompanyId { get; set; }
        public Company Company { get; set; } = null!;

        public int SmsAccountId { get; set; }
        public SmsAccount SmsAccount { get; set; } = null!;

        /// <summary>Optional human label, e.g. "March water bill reminders".</summary>
        [MaxLength(200)]
        public string? Name { get; set; }

        [Required]
        public string Message { get; set; } = string.Empty;

        /// <summary>
        /// The sender ID actually used. Snapshotted rather than joined from
        /// SmsAccount, because a company may change its sender ID later and
        /// historical records must still show what recipients really saw.
        /// </summary>
        [MaxLength(20)]
        public string SenderId { get; set; } = string.Empty;

        public SmsCampaignType Type { get; set; }
        public SmsCampaignStatus Status { get; set; } = SmsCampaignStatus.Draft;

        /// <summary>Recipients after normalisation and de-duplication.</summary>
        public int RecipientCount { get; set; }

        /// <summary>
        /// Billable segments PER RECIPIENT for this message body, snapshotted
        /// at send time. Stored so the charge can be explained later without
        /// re-running the segment calculator against a message that may since
        /// have been edited.
        /// </summary>
        public int SegmentsPerRecipient { get; set; }

        /// <summary>
        /// Units actually deducted. Equals SegmentsPerRecipient multiplied by
        /// the number of recipients the gateway ACCEPTED - not by the number
        /// submitted, since rejected recipients are never billed.
        /// </summary>
        [Column(TypeName = "decimal(18,4)")]
        public decimal UnitsCharged { get; set; }

        public int AcceptedCount { get; set; }
        public int RejectedCount { get; set; }

        /// <summary>Requested future send time, if this was scheduled.</summary>
        public DateTime? ScheduledForUtc { get; set; }

        public DateTime? SentAtUtc { get; set; }

        /// <summary>Populated when the whole request failed, for display and debugging.</summary>
        [MaxLength(1000)]
        public string? FailureReason { get; set; }

        /// <summary>Who initiated this send. Kept for audit - "who sent that?" is a question that gets asked.</summary>
        [MaxLength(450)]
        public string? CreatedByUserId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public ICollection<SmsMessage> Messages { get; set; } = new List<SmsMessage>();
    }
}
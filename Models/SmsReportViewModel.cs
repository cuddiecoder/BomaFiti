using System;
using System.Collections.Generic;

namespace BomaFiti.Models
{
    /// <summary>One day's activity, for the volume chart.</summary>
    public record DailyVolume(DateTime Date, int Sent, int Delivered, int Failed);

    /// <summary>One failure reason and how often it occurred.</summary>
    public record FailureReason(string Description, string Explanation, int Count);

    /// <summary>One campaign's summary line.</summary>
    public record CampaignSummary(
        int Id,
        string Name,
        DateTime? SentAtUtc,
        int Recipients,
        int Delivered,
        int Failed,
        int AwaitingReport,
        decimal UnitsCharged);

    public class SmsReportViewModel
    {
        public DateTime FromUtc { get; set; }
        public DateTime ToUtc { get; set; }

        public int TotalSent { get; set; }
        public int TotalDelivered { get; set; }
        public int TotalFailed { get; set; }
        public int TotalAwaiting { get; set; }
        public decimal TotalUnits { get; set; }
        public int CampaignCount { get; set; }

        /// <summary>
        /// Delivered as a percentage of messages the gateway ACCEPTED, not of
        /// everyone submitted. A number the gateway refused outright was never
        /// a delivery attempt, so counting it against the rate would blame the
        /// network for a bad phone number.
        /// </summary>
        public int DeliveryRate => (TotalDelivered + TotalAwaiting + TotalFailed) > 0
            ? (int)Math.Round(TotalDelivered * 100.0 / (TotalDelivered + TotalAwaiting + TotalFailed))
            : 0;

        public List<DailyVolume> Daily { get; set; } = new();
        public List<FailureReason> Failures { get; set; } = new();
        public List<CampaignSummary> Campaigns { get; set; } = new();
    }
}
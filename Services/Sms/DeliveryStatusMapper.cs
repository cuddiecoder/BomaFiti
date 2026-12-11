using System;
using System.Collections.Generic;
using BomaFiti.Models;

namespace BomaFiti.Services.Sms
{
    /// <summary>
    /// Translates Advanta's delivery status descriptions into our own
    /// delivery states.
    ///
    /// WHY MAP FROM THE DESCRIPTION RATHER THAN THE NUMERIC CODE:
    /// Advanta reports delivery two ways, and only one of them includes a
    /// numeric status. The webhook payload carries just
    /// { description, messageid, timeTaken, timestamp } - no code at all.
    /// Since the webhook is the primary mechanism, the description string has
    /// to be authoritative, and the numeric code is treated as supplementary
    /// when it happens to be present.
    ///
    /// THE CAUTIOUS DEFAULT:
    /// Anything unrecognised leaves the message in its current state rather
    /// than guessing. Reporting an undelivered message as delivered is far
    /// worse than reporting nothing - a client acting on a false "delivered"
    /// has no reason to follow up, whereas an unresolved status is visibly
    /// unresolved. The raw description is always stored regardless, so an
    /// unmapped value is diagnosable rather than lost.
    /// </summary>
    public static class DeliveryStatusMapper
    {
        /// <summary>
        /// Confirmed delivered to the handset.
        /// "Success" is included because it appears in Advanta's own outbox
        /// UI, even though the docs describe DeliveredToTerminal.
        /// </summary>
        private static readonly HashSet<string> DeliveredStatuses = new(StringComparer.OrdinalIgnoreCase)
        {
            "DeliveredToTerminal",
            "Success",
            "Delivered"
        };

        /// <summary>
        /// Definitively not delivered, per Advanta's status descriptions:
        ///
        ///   AbsentSubscriber - number invalid or inactive (Safaricom).
        ///     NOTE: arrives 18-24 HOURS after sending, so a campaign can look
        ///     clean today and show failures tomorrow.
        ///   DeliveryImpossible - number inactive or blocked.
        ///   SenderName Blacklisted - recipient has blocked this sender ID or
        ///     all promotional messages.
        ///   Unknown - Airtel/Telkom blanket response for unreachable,
        ///     inactive or invalid numbers.
        /// </summary>
        private static readonly HashSet<string> FailedStatuses = new(StringComparer.OrdinalIgnoreCase)
        {
            "AbsentSubscriber",
            "DeliveryImpossible",
            "SenderName Blacklisted",
            "SenderNameBlacklisted",
            "Blacklisted",
            "Unknown",
            "Rejected",
            "Expired",
            "Undeliverable"
        };

        /// <summary>
        /// Genuinely ambiguous or still in progress - NOT treated as either
        /// outcome.
        ///
        /// SentToNetwork deserves particular note. Advanta's own description:
        /// "either in a poor network coverage area or turned off. Also,
        /// messages might have been delivered, but the Mobile Network Operator
        /// failed to send back a delivery report."
        ///
        /// So it may well have arrived. Calling it delivered would overstate;
        /// calling it failed would understate. Leaving it as Sent is the only
        /// honest reading, and the stored description makes the real situation
        /// visible to anyone who looks.
        /// </summary>
        private static readonly HashSet<string> PendingStatuses = new(StringComparer.OrdinalIgnoreCase)
        {
            "SentToNetwork",
            "Scheduled",
            "Queued",
            "Submitted"
        };

        /// <summary>
        /// Maps a description to a delivery state, or null when the status is
        /// unrecognised or still pending - in which case the caller should
        /// leave the existing state untouched.
        /// </summary>
        public static SmsDeliveryStatus? Map(string? description)
        {
            if (string.IsNullOrWhiteSpace(description)) return null;

            var trimmed = description.Trim();

            if (DeliveredStatuses.Contains(trimmed)) return SmsDeliveryStatus.Delivered;
            if (FailedStatuses.Contains(trimmed)) return SmsDeliveryStatus.Failed;

            // Pending and unrecognised are handled identically - both mean
            // "do not change the current state". They are separated only so
            // IsRecognised can distinguish a known waiting state from a
            // status nobody has accounted for.
            return null;
        }

        /// <summary>
        /// True when the status is one we know about, whether or not it
        /// resolves to a final state. Lets an unexpected value be logged for
        /// attention without treating every SentToNetwork as a surprise.
        /// </summary>
        public static bool IsRecognised(string? description)
        {
            if (string.IsNullOrWhiteSpace(description)) return false;

            var trimmed = description.Trim();

            return DeliveredStatuses.Contains(trimmed)
                || FailedStatuses.Contains(trimmed)
                || PendingStatuses.Contains(trimmed);
        }

        /// <summary>
        /// A plain-English explanation for the UI. Advanta's raw values are
        /// accurate but opaque - a client seeing "AbsentSubscriber" has no
        /// idea whether that is their problem or ours.
        /// </summary>
        public static string Explain(string? description)
        {
            if (string.IsNullOrWhiteSpace(description)) return "No report yet.";

            var trimmed = description.Trim();

            if (trimmed.Equals("DeliveredToTerminal", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("Success", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("Delivered", StringComparison.OrdinalIgnoreCase))
            {
                return "Delivered to the handset.";
            }

            if (trimmed.Equals("AbsentSubscriber", StringComparison.OrdinalIgnoreCase))
            {
                return "The number does not exist or is inactive. Safaricom reports this 18-24 hours after sending.";
            }

            if (trimmed.Equals("DeliveryImpossible", StringComparison.OrdinalIgnoreCase))
            {
                return "The number is inactive or blocked.";
            }

            if (trimmed.Equals("SenderName Blacklisted", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("SenderNameBlacklisted", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("Blacklisted", StringComparison.OrdinalIgnoreCase))
            {
                return "The recipient has blocked this sender ID or all promotional messages.";
            }

            if (trimmed.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            {
                return "Airtel or Telkom reported the number as unreachable, inactive or invalid.";
            }

            if (trimmed.Equals("SentToNetwork", StringComparison.OrdinalIgnoreCase))
            {
                return "Handed to the network. The phone may be off or out of coverage - or it may have arrived without the network confirming.";
            }

            if (trimmed.Equals("Scheduled", StringComparison.OrdinalIgnoreCase))
            {
                return "Queued for delivery.";
            }

            return trimmed;
        }
    }
}
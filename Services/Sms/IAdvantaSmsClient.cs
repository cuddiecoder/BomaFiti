using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BomaFiti.Services.Sms
{
    /// <summary>
    /// One tenant's Advanta credentials. Passed per call rather than read
    /// from global configuration, because each tenant is a separate Partner
    /// on Boma Fiti's white-label Advanta platform with their own key.
    /// </summary>
    public record AdvantaCredentials(string ApiKey, string PartnerId, string? BaseUrl = null, string Provider = "Advanta", CustomSmsGatewaySettings? CustomSettings = null);

    /// <summary>
    /// The outcome for ONE recipient within a send request. Advanta returns
    /// a per-recipient result array, so a single API call can partially
    /// succeed - some numbers accepted, others rejected.
    ///
    /// This distinction is financially important: a company must only be
    /// billed for the recipients Advanta actually accepted.
    /// </summary>
    public record AdvantaRecipientResult(
        string Mobile,
        bool Accepted,
        int ResponseCode,
        string? ResponseDescription,
        string? MessageId,
        int? NetworkId);

    /// <summary>
    /// The overall outcome of a send request.
    ///
    /// Note the deliberate separation between "the request failed" and
    /// "the request succeeded but some recipients were rejected". A caller
    /// that only checks a single boolean would bill incorrectly in the
    /// partial-success case, which is why per-recipient results are always
    /// returned.
    /// </summary>
    public record AdvantaSendResult(
        bool RequestSucceeded,
        IReadOnlyList<AdvantaRecipientResult> Recipients,
        string? FailureReason,
        string? RawResponse)
    {
        /// <summary>Recipients Advanta accepted - the ones that should be billed.</summary>
        public IEnumerable<AdvantaRecipientResult> AcceptedRecipients =>
            Recipients.Where(r => r.Accepted);

        public int AcceptedCount => Recipients.Count(r => r.Accepted);
        public int RejectedCount => Recipients.Count(r => !r.Accepted);
    }

    /// <summary>
    /// One personalised message in a bulk request. clientsmsid is our own
    /// identifier, echoed back in the response - it is what lets a gateway
    /// result be tied to the spreadsheet row that produced it.
    /// </summary>
    public record AdvantaBulkMessage(int ClientSmsId, string Mobile, string Message);

    /// <summary>Result of a balance enquiry against one partner account.</summary>
    public record AdvantaBalanceResult(
        bool Success,
        decimal? Credit,
        string? PartnerId,
        string? Error);

    /// <summary>Result of crediting a child account from the reseller account.</summary>
    public record AdvantaCreditResult(
        bool Success,
        decimal? PreviousBalance,
        decimal? SmsUnits,
        decimal? NewBalance,
        string? Description,
        string? Error);

    /// <summary>
    /// A delivery report for one message.
    ///
    /// Deliberately tolerant about which fields are present, because the two
    /// sources differ: the webhook payload carries only a description,
    /// message id and timestamp, whereas /getdlr additionally returns a
    /// numeric status and network id. Code consuming this must therefore be
    /// able to work from the description alone.
    /// </summary>
    public record AdvantaDeliveryReport(
        bool Success,
        string? MessageId,
        string? Description,
        int? StatusCode,
        int? NetworkId,
        DateTime? DeliveredAtUtc,
        string? Error);

    /// <summary>
    /// Talks to Advanta's SMS gateway.
    ///
    /// Behind an interface so that the whole pipeline can be tested with a
    /// fake, and so the gateway could be swapped without touching business
    /// logic. This interface knows nothing about billing - it reports what
    /// Advanta said; deciding what to charge is the caller's job.
    /// </summary>
    public interface IAdvantaSmsClient
    {
        /// <summary>
        /// Sends one message body to one or more recipients, using the
        /// supplied account's credentials, gateway URL, and sender ID.
        /// </summary>
        Task<AdvantaSendResult> SendAsync(
            AdvantaCredentials credentials,
            string senderId,
            IReadOnlyList<string> mobiles,
            string message,
            DateTime? scheduledFor = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Sends up to 1000 DIFFERENT messages in one request, each to its own
        /// recipient.
        ///
        /// Distinct from SendAsync, which sends one message body to many
        /// numbers. This is the endpoint behind Custom SMS, where every
        /// recipient gets personalised text built from a spreadsheet row.
        ///
        /// Per Advanta's docs, the credentials and shortcode must be identical
        /// across every entry in the list - a mismatch silently falls back to
        /// whatever the first entry carried, so they are set once here rather
        /// than per message.
        /// </summary>
        Task<AdvantaSendResult> SendBulkAsync(
            AdvantaCredentials credentials,
            string senderId,
            IReadOnlyList<AdvantaBulkMessage> messages,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads the real credit balance held in an Advanta account. Used to
        /// reconcile against Boma Fiti's own ledger - see the note on
        /// SmsAccount.AdvantaReportedBalance about why they differ.
        /// </summary>
        Task<AdvantaBalanceResult> GetBalanceAsync(
            AdvantaCredentials credentials,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Transfers credit from Trustline's RESELLER account to a child
        /// account.
        ///
        /// IMPORTANT: amountKes is in Kenyan Shillings, NOT units. Advanta
        /// converts it to units using the SMS rate configured for that child
        /// on their platform - which is a separate setting from Trustline's
        /// own SellRatePerUnit. If the two disagree, the units a tenant
        /// actually receives will not match what our ledger says they bought.
        ///
        /// The credentials here must be the RESELLER's (Trustline's), not
        /// the child's.
        /// </summary>
        Task<AdvantaCreditResult> CreditChildAsync(
            AdvantaCredentials resellerCredentials,
            string childId,
            decimal amountKes,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Fetches the delivery report for one message.
        ///
        /// Used to fill gaps rather than as the primary mechanism - the
        /// webhook delivers statuses as they happen, whereas polling every
        /// message would mean one API call per message with most of those
        /// calls returning nothing new.
        /// </summary>
        Task<AdvantaDeliveryReport> GetDeliveryReportAsync(
            AdvantaCredentials credentials,
            string messageId,
            CancellationToken cancellationToken = default);
    }
}

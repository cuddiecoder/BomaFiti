using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;

namespace BomaFiti.Services.Sms
{
    /// <summary>
    /// What a caller needs to know after attempting a send. Carries the
    /// campaign so the UI can link straight to its detail/outbox view.
    /// </summary>
    public record SmsSendResult(
        bool Success,
        string? Error,
        SmsCampaign? Campaign,
        int AcceptedCount,
        int RejectedCount,
        decimal UnitsCharged,
        IReadOnlyList<PhoneNormalizationResult> InvalidNumbers);

    /// <summary>
    /// A dry-run cost estimate, shown to the user BEFORE they commit to a
    /// send. Sending 5,000 messages without seeing the cost first is how
    /// clients end up with surprise zero balances.
    ///
    /// Note that CurrentBalance here is the ADVANTA-reported balance, not
    /// Trustline's ledger figure. Those are different numbers, and only the
    /// Advanta one determines whether a send will actually succeed - showing
    /// the ledger figure would let a user confidently submit a send the
    /// gateway then rejects for insufficient credit.
    /// </summary>
    public record SmsCostEstimate(
        int ValidRecipients,
        int InvalidRecipients,
        int SegmentsPerRecipient,
        SmsEncoding Encoding,
        int CharacterCount,
        decimal TotalUnits,
        decimal CurrentBalance,
        DateTime? BalanceCheckedAtUtc,
        bool HasSufficientBalance,
        IReadOnlyList<PhoneNormalizationResult> InvalidNumbers);

    public interface ISmsSendService
    {
        Task<SmsCostEstimate> EstimateAsync(int companyId, string? message, IEnumerable<string?> rawRecipients);

        Task<SmsSendResult> SendAsync(
            int companyId,
            string? userId,
            string message,
            IEnumerable<string?> rawRecipients,
            SmsCampaignType campaignType,
            string? campaignName = null,
            DateTime? scheduledForUtc = null,
            CancellationToken cancellationToken = default);
        /// <summary>
        /// Sends personalised messages - one distinct body per recipient.
        /// Separate from SendAsync because the billing shape differs: cost is
        /// the SUM of each row's segments, not one segment count multiplied
        /// by a recipient count.
        /// </summary>
        Task<SmsSendResult> SendCustomAsync(
            int companyId,
            string? userId,
            IReadOnlyList<CustomMessage> messages,
            string? campaignName = null,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Orchestrates sending SMS: validation, cost calculation, unit
    /// reservation, gateway dispatch, and reconciliation.
    ///
    /// ============ TWO BALANCES, ONE AUTHORITY ============
    ///
    /// There are deliberately two unit figures per tenant:
    ///
    ///   SmsAccount.AdvantaReportedBalance - what Advanta says is spendable.
    ///     This is AUTHORITATIVE for whether a send can go ahead, and is what
    ///     the user is shown.
    ///
    ///   SmsAccount.UnitBalance - Boma Fiti's own ledger, recording what the
    ///     tenant bought at Trustline's sell rate. This is authoritative for
    ///     BILLING and reconciliation, and is deliberately allowed to diverge.
    ///
    /// Gating sends on the ledger would let a send through that Advanta then
    /// refuses; gating billing on Advanta's figure would lose the record of
    /// what was actually sold. Hence both, each used for what it is true about.
    ///
    /// ============ THE MONEY-CRITICAL PART ============
    ///
    /// Sending involves two systems that cannot be updated atomically
    /// together: our database, and Advanta's gateway over HTTP. This service
    /// deliberately errs toward OVER-charging the company (recoverable with
    /// an adjustment, and fully visible in the ledger) rather than
    /// under-charging (silently free SMS that nobody notices).
    ///
    /// Order of operations:
    ///
    ///   1. Validate, compute cost, and verify the real Advanta balance.
    ///   2. RESERVE the full cost in a DB transaction - ledger row written
    ///      and balance decremented together, then committed.
    ///   3. Dispatch to the gateway. This happens OUTSIDE any DB transaction:
    ///      holding one open across a network call would keep row locks for
    ///      the duration of an unpredictable HTTP request.
    ///   4. RECONCILE - refund units for any recipient the gateway rejected.
    ///
    /// A crash between (2) and (3) leaves units reserved for a send that
    /// never happened. That is visible as a Consumption row against a
    /// campaign left in Sending status, which is intentionally detectable
    /// rather than silent.
    /// </summary>
    public class SmsSendService : ISmsSendService
    {
        private readonly BomaPlatformDbContext _db;
        private readonly IAdvantaSmsClient _gateway;
        private readonly ISmsBalanceService _balanceService;
        private readonly ILogger<SmsSendService> _logger;
        private readonly CustomSmsGatewaySettingsProtector _customSettingsProtector;

        public SmsSendService(
            BomaPlatformDbContext db,
            IAdvantaSmsClient gateway,
            ISmsBalanceService balanceService,
            ILogger<SmsSendService> logger,
            CustomSmsGatewaySettingsProtector customSettingsProtector)
        {
            _db = db;
            _gateway = gateway;
            _balanceService = balanceService;
            _logger = logger;
            _customSettingsProtector = customSettingsProtector;
        }

        /// <summary>
        /// Calculates what a send WOULD cost, without sending anything or
        /// touching the ledger. Safe to call repeatedly as a user types -
        /// deliberately reads the CACHED Advanta balance rather than forcing
        /// a refresh, so keystrokes do not each trigger an API call.
        /// </summary>
        public async Task<SmsCostEstimate> EstimateAsync(
            int companyId, string? message, IEnumerable<string?> rawRecipients)
        {
            var (valid, invalid) = PhoneNumberNormalizer.NormalizeBatch(rawRecipients);
            var segmentInfo = SmsSegmentCalculator.Calculate(message);
            var totalUnits = (decimal)segmentInfo.SegmentCount * valid.Count;

            var account = await _db.SmsAccounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.CompanyId == companyId);

            // The Advanta figure, NOT account.UnitBalance. A null (never
            // checked) is treated as zero rather than as unlimited, so an
            // unverified account cannot send blind.
            var balance = account?.AdvantaReportedBalance ?? 0m;

            return new SmsCostEstimate(
                valid.Count,
                invalid.Count,
                segmentInfo.SegmentCount,
                segmentInfo.Encoding,
                segmentInfo.CharacterCount,
                totalUnits,
                balance,
                account?.AdvantaBalanceCheckedAtUtc,
                balance >= totalUnits,
                invalid);
        }

        public async Task<SmsSendResult> SendAsync(
            int companyId,
            string? userId,
            string message,
            IEnumerable<string?> rawRecipients,
            SmsCampaignType campaignType,
            string? campaignName = null,
            DateTime? scheduledForUtc = null,
            CancellationToken cancellationToken = default)
        {
            // ---------- 1. Validate ----------

            var (validRecipients, invalidNumbers) =
                PhoneNumberNormalizer.NormalizeBatch(rawRecipients);

            if (string.IsNullOrWhiteSpace(message))
            {
                return Fail("Message body cannot be empty.", invalidNumbers);
            }

            if (validRecipients.Count == 0)
            {
                return Fail("No valid recipients. Check the numbers and try again.", invalidNumbers);
            }

            var account = await _db.SmsAccounts
                .FirstOrDefaultAsync(a => a.CompanyId == companyId, cancellationToken);

            if (account == null)
            {
                return Fail("This company has no SMS account configured.", invalidNumbers);
            }

            if (!account.IsActive)
            {
                return Fail("SMS sending is suspended for this company.", invalidNumbers);
            }

            if (string.IsNullOrWhiteSpace(account.SenderId))
            {
                _logger.LogError(
                    "SMS account {SmsAccountId} for company {CompanyId} has no sender ID.",
                    account.Id, companyId);
                return Fail(
                    $"SMS account {account.Id} for company {companyId} has no sender ID. Save the approved sender ID in this company's SMS Provider Settings.",
                    invalidNumbers);
            }

            if (string.Equals(account.SmsProvider, "Custom", StringComparison.OrdinalIgnoreCase) ? _customSettingsProtector.Unprotect(account.CustomSmsGatewaySettingsProtected) == null : string.IsNullOrWhiteSpace(account.AdvantaApiKey) || string.IsNullOrWhiteSpace(account.AdvantaPartnerId))
            {
                // Caught here rather than letting the gateway reject it with
                // an opaque "invalid credentials" code, which would look like
                // a platform fault rather than a setup step that was missed.
                return Fail(
                    "This company's SMS gateway credentials are not configured. Contact Boma Fiti support.",
                    invalidNumbers);
            }

            var segmentInfo = SmsSegmentCalculator.Calculate(message);
            var unitsRequired = (decimal)segmentInfo.SegmentCount * validRecipients.Count;

            // Gated on the ADVANTA balance, not the ledger. A refresh is
            // forced rather than trusting the cached figure, because sending
            // against a stale balance is exactly the case where being
            // slightly out of date causes a real, user-visible failure.
            var balanceCheck = await _balanceService.RefreshTenantBalanceAsync(companyId, cancellationToken);

            if (!balanceCheck.Success)
            {
                return Fail(
                    $"Could not verify the SMS balance with the gateway: {balanceCheck.Error}",
                    invalidNumbers);
            }

            var spendable = balanceCheck.Balance ?? 0m;

            if (spendable < unitsRequired)
            {
                return Fail(
                    $"Insufficient units. This send needs {unitsRequired:N0} but only {spendable:N0} are available.",
                    invalidNumbers);
            }

            // ---------- 2. Reserve units + create campaign ----------

            SmsCampaign campaign;

            await using (var tx = await _db.Database.BeginTransactionAsync(cancellationToken))
            {
                var lockedAccount = await _db.SmsAccounts
                    .FirstAsync(a => a.Id == account.Id, cancellationToken);

                // No second balance guard here: the authoritative check is
                // against Advanta above, and Advanta enforces its own limit
                // at send time regardless. The ledger is allowed to go
                // negative, which is deliberate - it means "this tenant has
                // consumed more than our records show they bought", which is
                // a reconciliation signal worth preserving rather than
                // silently blocking.

                campaign = new SmsCampaign
                {
                    CompanyId = companyId,
                    SmsAccountId = lockedAccount.Id,
                    Name = campaignName,
                    Message = message,
                    SenderId = lockedAccount.SenderId!,
                    Type = campaignType,
                    Status = SmsCampaignStatus.Sending,
                    RecipientCount = validRecipients.Count,
                    SegmentsPerRecipient = segmentInfo.SegmentCount,
                    UnitsCharged = unitsRequired,
                    ScheduledForUtc = scheduledForUtc,
                    CreatedByUserId = userId
                };
                _db.SmsCampaigns.Add(campaign);
                await _db.SaveChangesAsync(cancellationToken);

                // One message row per recipient, created up-front in Pending
                // state. Creating them before dispatch means that even if the
                // gateway call fails catastrophically, there is still a
                // complete record of exactly who was meant to receive this.
                foreach (var mobile in validRecipients)
                {
                    _db.SmsMessages.Add(new SmsMessage
                    {
                        SmsCampaignId = campaign.Id,
                        CompanyId = companyId,
                        Mobile = mobile,
                        Status = SmsDeliveryStatus.Pending
                    });
                }

                // Ledger row and balance update, together, per the
                // UnitTransaction design rules.
                lockedAccount.UnitBalance -= unitsRequired;

                _db.UnitTransactions.Add(new UnitTransaction
                {
                    SmsAccountId = lockedAccount.Id,
                    Type = UnitTransactionType.Consumption,
                    Units = -unitsRequired, // negative: units leaving the account
                    BalanceAfter = lockedAccount.UnitBalance,
                    SmsCampaignId = campaign.Id,
                    Notes = $"{campaignType} send to {validRecipients.Count} recipient(s), " +
                            $"{segmentInfo.SegmentCount} segment(s) each.",
                    PerformedByUserId = userId
                });

                await _db.SaveChangesAsync(cancellationToken);
                await tx.CommitAsync(cancellationToken);
            }

            // ---------- 3. Dispatch (outside any DB transaction) ----------

            // Credentials come from the tenant's own SmsAccount, not global
            // configuration - each tenant is a separate Partner on Advanta's
            // platform with their own API key, so a send must be made under
            // the credentials belonging to the company being billed for it.
            var credentials = SmsGatewayAccountCredentials.Create(account, _customSettingsProtector);

            var gatewayResult = await _gateway.SendAsync(
                credentials,
                campaign.SenderId,
                validRecipients,
                message,
                scheduledForUtc,
                cancellationToken);

            // ---------- 4. Reconcile ----------

            if (!gatewayResult.RequestSucceeded)
            {
                // Nothing was sent at all - refund the entire reservation.
                await RefundAsync(account.Id, campaign, unitsRequired,
                    $"Full refund - gateway rejected the request: {gatewayResult.FailureReason}",
                    userId, cancellationToken);

                campaign.Status = SmsCampaignStatus.Failed;
                campaign.FailureReason = gatewayResult.FailureReason;
                campaign.UnitsCharged = 0;
                campaign.AcceptedCount = 0;
                campaign.RejectedCount = validRecipients.Count;

                await _db.SmsMessages
                    .Where(m => m.SmsCampaignId == campaign.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(m => m.Status, SmsDeliveryStatus.Rejected)
                        .SetProperty(m => m.ResponseDescription, gatewayResult.FailureReason),
                        cancellationToken);

                await _db.SaveChangesAsync(cancellationToken);

                return new SmsSendResult(false, gatewayResult.FailureReason, campaign,
                    0, validRecipients.Count, 0, invalidNumbers);
            }

            // Update each message row with its individual gateway outcome.
            var messages = await _db.SmsMessages
                .Where(m => m.SmsCampaignId == campaign.Id)
                .ToListAsync(cancellationToken);

            var byMobile = messages.ToDictionary(m => m.Mobile);
            var now = DateTime.UtcNow;

            foreach (var r in gatewayResult.Recipients)
            {
                if (!byMobile.TryGetValue(r.Mobile, out var msg)) continue;

                msg.Status = r.Accepted ? SmsDeliveryStatus.Sent : SmsDeliveryStatus.Rejected;
                msg.GatewayMessageId = r.MessageId;
                msg.ResponseCode = r.ResponseCode;
                msg.ResponseDescription = r.ResponseDescription;
                msg.NetworkId = r.NetworkId;
                if (r.Accepted) msg.SentAtUtc = now;
            }

            var accepted = gatewayResult.AcceptedCount;
            var rejected = gatewayResult.RejectedCount;

            // Refund units for recipients the gateway refused. They were
            // reserved optimistically; only accepted recipients are billed.
            var unitsToRefund = (decimal)segmentInfo.SegmentCount * rejected;

            if (unitsToRefund > 0)
            {
                await RefundAsync(account.Id, campaign, unitsToRefund,
                    $"Refund for {rejected} recipient(s) rejected by the gateway.",
                    userId, cancellationToken);
            }

            campaign.Status = rejected == 0
                ? SmsCampaignStatus.Sent
                : (accepted == 0 ? SmsCampaignStatus.Failed : SmsCampaignStatus.PartiallySent);
            campaign.AcceptedCount = accepted;
            campaign.RejectedCount = rejected;
            campaign.UnitsCharged = unitsRequired - unitsToRefund;
            campaign.SentAtUtc = now;

            await _db.SaveChangesAsync(cancellationToken);

            // The Advanta balance has now changed as a result of this send,
            // so the cached figure is refreshed immediately rather than left
            // stale until someone next presses refresh.
            await _balanceService.RefreshTenantBalanceAsync(companyId, cancellationToken);

            _logger.LogInformation(
                "Campaign {CampaignId} for company {CompanyId}: {Accepted} accepted, {Rejected} rejected, {Units} units charged.",
                campaign.Id, companyId, accepted, rejected, campaign.UnitsCharged);

            return new SmsSendResult(
                accepted > 0,
                accepted == 0 ? "No recipients were accepted by the gateway." : null,
                campaign, accepted, rejected, campaign.UnitsCharged, invalidNumbers);
        }

        public async Task<SmsSendResult> SendCustomAsync(
            int companyId,
            string? userId,
            IReadOnlyList<CustomMessage> messages,
            string? campaignName = null,
            CancellationToken cancellationToken = default)
        {
            var empty = Array.Empty<PhoneNormalizationResult>();

            if (messages == null || messages.Count == 0)
            {
                return Fail("There are no messages to send.", empty);
            }

            var account = await _db.SmsAccounts
                .FirstOrDefaultAsync(a => a.CompanyId == companyId, cancellationToken);

            if (account == null)
            {
                return Fail("This company has no SMS account configured.", empty);
            }

            if (!account.IsActive)
            {
                return Fail("SMS sending is suspended for this company.", empty);
            }

            if (string.IsNullOrWhiteSpace(account.SenderId))
            {
                _logger.LogError(
                    "SMS account {SmsAccountId} for company {CompanyId} has no sender ID.",
                    account.Id, companyId);
                return Fail(
                    $"SMS account {account.Id} for company {companyId} has no sender ID. Save the approved sender ID in this company's SMS Provider Settings.",
                    empty);
            }

            if (string.Equals(account.SmsProvider, "Custom", StringComparison.OrdinalIgnoreCase) ? _customSettingsProtector.Unprotect(account.CustomSmsGatewaySettingsProtected) == null : string.IsNullOrWhiteSpace(account.AdvantaApiKey) || string.IsNullOrWhiteSpace(account.AdvantaPartnerId))
            {
                return Fail(
                    "This company's SMS gateway credentials are not configured. Contact Boma Fiti support.",
                    empty);
            }

            // SUMMED, not multiplied. Each personalised message can be a
            // different length, so one recipient might cost 1 segment and
            // another 3 - a per-recipient average would misbill both.
            var unitsRequired = (decimal)messages
                .Sum(m => SmsSegmentCalculator.Calculate(m.Message).SegmentCount);

            var balanceCheck = await _balanceService.RefreshTenantBalanceAsync(companyId, cancellationToken);

            if (!balanceCheck.Success)
            {
                return Fail(
                    $"Could not verify the SMS balance with the gateway: {balanceCheck.Error}",
                    empty);
            }

            var spendable = balanceCheck.Balance ?? 0m;

            if (spendable < unitsRequired)
            {
                return Fail(
                    $"Insufficient units. This send needs {unitsRequired:N0} but only {spendable:N0} are available.",
                    empty);
            }

            SmsCampaign campaign;

            await using (var tx = await _db.Database.BeginTransactionAsync(cancellationToken))
            {
                var lockedAccount = await _db.SmsAccounts
                    .FirstAsync(a => a.Id == account.Id, cancellationToken);

                campaign = new SmsCampaign
                {
                    CompanyId = companyId,
                    SmsAccountId = lockedAccount.Id,
                    Name = campaignName,
                    // The first message stands in as the campaign body. There
                    // is no single "the message" for a personalised send, but
                    // the outbox needs something recognisable to display, and
                    // an example is more useful than the raw template.
                    Message = messages[0].Message,
                    SenderId = lockedAccount.SenderId!,
                    Type = SmsCampaignType.Custom,
                    Status = SmsCampaignStatus.Sending,
                    RecipientCount = messages.Count,
                    // Meaningless for a custom send since rows differ; recorded
                    // as the average so the column is not misleadingly blank.
                    SegmentsPerRecipient = (int)Math.Ceiling((double)unitsRequired / messages.Count),
                    UnitsCharged = unitsRequired,
                    CreatedByUserId = userId
                };
                _db.SmsCampaigns.Add(campaign);
                await _db.SaveChangesAsync(cancellationToken);

                foreach (var m in messages)
                {
                    _db.SmsMessages.Add(new SmsMessage
                    {
                        SmsCampaignId = campaign.Id,
                        CompanyId = companyId,
                        Mobile = m.Mobile,
                        MessageBody = m.Message,
                        Status = SmsDeliveryStatus.Pending
                    });
                }

                lockedAccount.UnitBalance -= unitsRequired;

                _db.UnitTransactions.Add(new UnitTransaction
                {
                    SmsAccountId = lockedAccount.Id,
                    Type = UnitTransactionType.Consumption,
                    Units = -unitsRequired,
                    BalanceAfter = lockedAccount.UnitBalance,
                    SmsCampaignId = campaign.Id,
                    Notes = $"Custom send to {messages.Count} recipient(s), {unitsRequired:N0} segment(s) total.",
                    PerformedByUserId = userId
                });

                await _db.SaveChangesAsync(cancellationToken);
                await tx.CommitAsync(cancellationToken);
            }

            var credentials = SmsGatewayAccountCredentials.Create(account, _customSettingsProtector);

            // clientsmsid is the campaign's message index, so a gateway result
            // can be traced back to the spreadsheet row that produced it.
            var bulkMessages = messages
                .Select((m, i) => new AdvantaBulkMessage(i + 1, m.Mobile, m.Message))
                .ToList();

            var gatewayResult = await _gateway.SendBulkAsync(
                credentials, campaign.SenderId, bulkMessages, cancellationToken);

            if (!gatewayResult.RequestSucceeded)
            {
                await RefundAsync(account.Id, campaign, unitsRequired,
                    $"Full refund - gateway rejected the request: {gatewayResult.FailureReason}",
                    userId, cancellationToken);

                campaign.Status = SmsCampaignStatus.Failed;
                campaign.FailureReason = gatewayResult.FailureReason;
                campaign.UnitsCharged = 0;
                campaign.AcceptedCount = 0;
                campaign.RejectedCount = messages.Count;

                await _db.SmsMessages
                    .Where(m => m.SmsCampaignId == campaign.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(m => m.Status, SmsDeliveryStatus.Rejected)
                        .SetProperty(m => m.ResponseDescription, gatewayResult.FailureReason),
                        cancellationToken);

                await _db.SaveChangesAsync(cancellationToken);

                return new SmsSendResult(false, gatewayResult.FailureReason, campaign,
                    0, messages.Count, 0, empty);
            }

            var rows = await _db.SmsMessages
                .Where(m => m.SmsCampaignId == campaign.Id)
                .ToListAsync(cancellationToken);

            var byMobile = rows.GroupBy(m => m.Mobile).ToDictionary(g => g.Key, g => g.First());
            var now = DateTime.UtcNow;

            foreach (var r in gatewayResult.Recipients)
            {
                if (!byMobile.TryGetValue(r.Mobile, out var msg)) continue;

                msg.Status = r.Accepted ? SmsDeliveryStatus.Sent : SmsDeliveryStatus.Rejected;
                msg.GatewayMessageId = r.MessageId;
                msg.ResponseCode = r.ResponseCode;
                msg.ResponseDescription = r.ResponseDescription;
                msg.NetworkId = r.NetworkId;
                if (r.Accepted) msg.SentAtUtc = now;
            }

            var accepted = gatewayResult.AcceptedCount;
            var rejected = gatewayResult.RejectedCount;

            // Refunded at the AVERAGE per-message rate. Advanta's response
            // does not say which specific rows it refused, only which numbers,
            // so an exact per-row refund is not reconstructible. The average
            // is the closest honest approximation, and the ledger note records
            // that it is one.
            var averagePerMessage = unitsRequired / messages.Count;
            var unitsToRefund = averagePerMessage * rejected;

            if (unitsToRefund > 0)
            {
                await RefundAsync(account.Id, campaign, unitsToRefund,
                    $"Refund for {rejected} rejected recipient(s), at the average per-message rate.",
                    userId, cancellationToken);
            }

            campaign.Status = rejected == 0
                ? SmsCampaignStatus.Sent
                : (accepted == 0 ? SmsCampaignStatus.Failed : SmsCampaignStatus.PartiallySent);
            campaign.AcceptedCount = accepted;
            campaign.RejectedCount = rejected;
            campaign.UnitsCharged = unitsRequired - unitsToRefund;
            campaign.SentAtUtc = now;

            await _db.SaveChangesAsync(cancellationToken);
            await _balanceService.RefreshTenantBalanceAsync(companyId, cancellationToken);

            _logger.LogInformation(
                "Custom campaign {CampaignId} for company {CompanyId}: {Accepted} accepted, {Rejected} rejected, {Units} units.",
                campaign.Id, companyId, accepted, rejected, campaign.UnitsCharged);

            return new SmsSendResult(
                accepted > 0,
                accepted == 0 ? "No recipients were accepted by the gateway." : null,
                campaign, accepted, rejected, campaign.UnitsCharged, empty);
        }
        /// <summary>
        /// Appends a Refund row and credits the balance back, in its own
        /// transaction. Never edits the original Consumption row - the
        /// ledger is append-only, so a refund is recorded as its own event
        /// and both remain visible in the account history.
        /// </summary>
        private async Task RefundAsync(
            int smsAccountId, SmsCampaign campaign, decimal units,
            string reason, string? userId, CancellationToken cancellationToken)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);

            var account = await _db.SmsAccounts.FirstAsync(a => a.Id == smsAccountId, cancellationToken);
            account.UnitBalance += units;

            _db.UnitTransactions.Add(new UnitTransaction
            {
                SmsAccountId = smsAccountId,
                Type = UnitTransactionType.Refund,
                Units = units, // positive: units returning to the account
                BalanceAfter = account.UnitBalance,
                SmsCampaignId = campaign.Id,
                Notes = reason,
                PerformedByUserId = userId
            });

            await _db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }

        private static SmsSendResult Fail(string error, IReadOnlyList<PhoneNormalizationResult> invalid) =>
            new(false, error, null, 0, 0, 0, invalid);
    }
}

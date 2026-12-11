using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;

namespace BomaFiti.Services.Sms
{
    /// <summary>
    /// A parsed recipient line, before sending.
    /// </summary>
    public record ParsedAirtimeRecipient(string Mobile, decimal AmountKes, int LineNumber);

    /// <summary>
    /// The result of parsing recipient input, with errors itemised by line so
    /// a user can fix a specific row rather than re-checking the whole list.
    /// </summary>
    public record AirtimeParseResult(
        IReadOnlyList<ParsedAirtimeRecipient> Valid,
        IReadOnlyList<string> Errors,
        decimal TotalAmount);

    public record AirtimeSendOutcome(
        bool Success,
        string? Error,
        AirtimeDisbursement? Disbursement,
        int AcceptedCount,
        int RejectedCount,
        decimal AcceptedAmount);

    public interface IAirtimeService
    {
        /// <summary>
        /// Parses "number,amount" lines into validated recipients. Pure - it
        /// touches nothing and sends nothing, so it is safe to call as the
        /// user types.
        /// </summary>
        AirtimeParseResult Parse(string? input);

        Task<AirtimeSendOutcome> SendAsync(
             int companyId,
             string? userId,
             IReadOnlyList<ParsedAirtimeRecipient> recipients,
             string? name = null,
             AirtimeCredentials? credentialsOverride = null,
             CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Orchestrates airtime disbursement.
    ///
    /// DELIBERATELY UNLIKE THE SMS SEND PATH:
    ///
    /// SMS reserves units before sending and refunds what the gateway rejects,
    /// because units are a balance we maintain. Airtime has no such balance -
    /// Advanta exposes no endpoint for it - so there is nothing to reserve
    /// against and nothing to refund. The record is written first, the request
    /// is made, and the outcome is recorded.
    ///
    /// The consequence is that a crash mid-send leaves a disbursement stuck at
    /// Pending with money possibly gone. That is why the record is written
    /// BEFORE the request rather than after: a Pending row with no outcome is
    /// a visible problem someone can investigate, whereas no row at all would
    /// be money that moved with no trace on this side.
    /// </summary>
    public class AirtimeService : IAirtimeService
    {
        private readonly BomaPlatformDbContext _db;
        private readonly IAirtimeClient _gateway;
        private readonly ILogger<AirtimeService> _logger;

        public AirtimeService(
            BomaPlatformDbContext db,
            IAirtimeClient gateway,
            ILogger<AirtimeService> logger)
        {
            _db = db;
            _gateway = gateway;
            _logger = logger;
        }

        public AirtimeParseResult Parse(string? input)
        {
            var valid = new List<ParsedAirtimeRecipient>();
            var errors = new List<string>();
            var seen = new HashSet<string>();

            if (string.IsNullOrWhiteSpace(input))
            {
                return new AirtimeParseResult(valid, errors, 0m);
            }

            var lines = input.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);

            for (var i = 0; i < lines.Length; i++)
            {
                var lineNumber = i + 1;
                var line = lines[i].Trim();

                if (line.Length == 0) continue;

                // Accepts comma, semicolon, tab or whitespace between the
                // number and the amount, since people paste from spreadsheets
                // and from notes with equal likelihood.
                var parts = line.Split(new[] { ',', ';', '\t', ' ' },
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                if (parts.Length < 2)
                {
                    errors.Add($"Line {lineNumber}: needs a number and an amount, e.g. 0712345678, 100");
                    continue;
                }

                var normalized = PhoneNumberNormalizer.Normalize(parts[0]);

                if (!normalized.IsValid)
                {
                    errors.Add($"Line {lineNumber}: {normalized.Error}");
                    continue;
                }

                // The amount is stripped of commas and currency prefixes,
                // since "KES 1,000" is a natural thing for someone to paste.
                var amountText = parts[1].Replace(",", "").Replace("KES", "", StringComparison.OrdinalIgnoreCase).Trim();

                if (!decimal.TryParse(amountText, out var amount))
                {
                    errors.Add($"Line {lineNumber}: '{parts[1]}' is not a valid amount.");
                    continue;
                }

                if (amount < AirtimeClient.MinAmount || amount > AirtimeClient.MaxAmount)
                {
                    errors.Add(
                        $"Line {lineNumber}: KES {amount:N2} is outside the allowed range " +
                        $"of {AirtimeClient.MinAmount:N0} to {AirtimeClient.MaxAmount:N0}.");
                    continue;
                }

                // A duplicate number is an ERROR here, not a silent skip as it
                // is for SMS. Sending the same person airtime twice costs real
                // money, so it deserves a decision rather than a quiet fix.
                if (!seen.Add(normalized.Normalized!))
                {
                    errors.Add($"Line {lineNumber}: {parts[0]} appears more than once. Remove the duplicate.");
                    continue;
                }

                valid.Add(new ParsedAirtimeRecipient(normalized.Normalized!, amount, lineNumber));
            }

            return new AirtimeParseResult(valid, errors, valid.Sum(v => v.AmountKes));
        }

        public async Task<AirtimeSendOutcome> SendAsync(
     int companyId,
     string? userId,
     IReadOnlyList<ParsedAirtimeRecipient> recipients,
     string? name = null,
     AirtimeCredentials? credentialsOverride = null,
     CancellationToken cancellationToken = default)
        {
            if (recipients == null || recipients.Count == 0)
            {
                return new AirtimeSendOutcome(false, "No recipients to send to.", null, 0, 0, 0m);
            }

            AirtimeCredentials credentials;

            if (credentialsOverride != null)
            {
                // Trustline sending on its own account. Skips the
                // SmsAccounts lookup and the AirtimeEnabled/config checks
                // entirely - those exist to gate TENANT sends against what
                // Trustline has provisioned for them, and do not apply when
                // Trustline is the one sending.
                credentials = credentialsOverride;
            }
            else
            {
                var account = await _db.SmsAccounts
                    .FirstOrDefaultAsync(a => a.CompanyId == companyId, cancellationToken);

                if (account == null)
                {
                    return new AirtimeSendOutcome(false, "This company has no account configured.", null, 0, 0, 0m);
                }

                if (!account.AirtimeEnabled)
                {
                    return new AirtimeSendOutcome(false,
                        "Airtime disbursement is not enabled for this company.", null, 0, 0, 0m);
                }

                if (string.IsNullOrWhiteSpace(account.AirtimeAppKey) ||
                    string.IsNullOrWhiteSpace(account.AirtimeAppToken))
                {
                    return new AirtimeSendOutcome(false,
                        "This company's airtime credentials are not configured. Contact Boma Fiti support.",
                        null, 0, 0, 0m);
                }

                credentials = new AirtimeCredentials(account.AirtimeAppKey, account.AirtimeAppToken);
            }

            var total = recipients.Sum(r => r.AmountKes);

            // Written BEFORE the request, deliberately - see the class note.
            // If the process dies mid-send, this row is the only evidence that
            // money may have moved.
            var disbursement = new AirtimeDisbursement
            {
                CompanyId = companyId,
                Name = name,
                Status = AirtimeStatus.Pending,
                RecipientCount = recipients.Count,
                TotalAmountKes = total,
                CreatedByUserId = userId
            };

            _db.AirtimeDisbursements.Add(disbursement);
            await _db.SaveChangesAsync(cancellationToken);

            foreach (var r in recipients)
            {
                _db.AirtimeRecipients.Add(new AirtimeRecipient
                {
                    AirtimeDisbursementId = disbursement.Id,
                    CompanyId = companyId,
                    Mobile = r.Mobile,
                    AmountKes = r.AmountKes,
                    Accepted = false
                });
            }
            await _db.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Airtime disbursement {Id} starting for company {CompanyId}: {Count} recipients, KES {Total}.",
                disbursement.Id, companyId, recipients.Count, total);

            var result = await _gateway.SendAsync(
                credentials,
                recipients.Select(r => new AirtimeRequestItem(r.Mobile, r.AmountKes)).ToList(),
                cancellationToken);

            if (!result.RequestSucceeded)
            {
                disbursement.Status = AirtimeStatus.Failed;
                disbursement.FailureReason = result.FailureReason;
                await _db.SaveChangesAsync(cancellationToken);

                _logger.LogError(
                    "Airtime disbursement {Id} failed: {Reason}", disbursement.Id, result.FailureReason);

                return new AirtimeSendOutcome(false, result.FailureReason, disbursement,
                    0, recipients.Count, 0m);
            }

            var rows = await _db.AirtimeRecipients
                .Where(r => r.AirtimeDisbursementId == disbursement.Id)
                .ToListAsync(cancellationToken);

            var byMobile = rows.GroupBy(r => r.Mobile).ToDictionary(g => g.Key, g => g.First());

            foreach (var item in result.Results)
            {
                if (!byMobile.TryGetValue(item.Mobile, out var row)) continue;

                row.Accepted = item.Accepted;
                row.ResponseCode = item.ResponseCode;
                row.ResponseMessage = item.Message;
                row.RequestId = item.RequestId;
                row.Discount = item.Discount;
            }

            disbursement.AcceptedCount = result.AcceptedCount;
            disbursement.RejectedCount = result.RejectedCount;
            disbursement.AcceptedAmountKes = result.AcceptedAmount;
            disbursement.TotalDiscount = result.TotalDiscount;
            disbursement.SentAtUtc = DateTime.UtcNow;

            disbursement.Status = result.RejectedCount == 0
                ? AirtimeStatus.Queued
                : (result.AcceptedCount == 0 ? AirtimeStatus.Failed : AirtimeStatus.PartiallySent);

            await _db.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Airtime disbursement {Id} complete: {Accepted} accepted (KES {Amount}), {Rejected} rejected.",
                disbursement.Id, result.AcceptedCount, result.AcceptedAmount, result.RejectedCount);

            return new AirtimeSendOutcome(
                result.AcceptedCount > 0,
                result.AcceptedCount == 0 ? "No recipients were accepted." : null,
                disbursement,
                result.AcceptedCount,
                result.RejectedCount,
                result.AcceptedAmount);
        }
    }
}
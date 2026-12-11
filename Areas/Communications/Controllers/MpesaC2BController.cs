using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Linq;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Text;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using Trustline.Boma.Services;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services.Boma;
using BomaFiti.Services.Payments;

namespace BomaFiti.Areas.Communications.Controllers
{
    /// <summary>
    /// Records C2B payments and reconciles matching Boma or SMS accounts.
    /// Both registered Daraja callback URLs include a private path token.
    /// </summary>
    [Area("Communications")]
    [Route("api/mpesa/c2b/{secret}")]
    [ApiController]
    [AllowAnonymous]
    public class MpesaC2BController : ControllerBase
    {
        private readonly BomaPlatformDbContext _db;
        private readonly IResellerCreditService _resellerCredit;
        private readonly BomaDbContext _boma;
        private readonly IPaymentService _bomaPayments;
        private readonly IBomaPaymentReceiptNotifier _bomaReceipts;
        private readonly ILogger<MpesaC2BController> _logger;
        private readonly IConfiguration _configuration;

        public MpesaC2BController(
            BomaPlatformDbContext db,
            IResellerCreditService resellerCredit,
            BomaDbContext boma,
            IPaymentService bomaPayments,
            IBomaPaymentReceiptNotifier bomaReceipts,
            ILogger<MpesaC2BController> logger,
            IConfiguration configuration)
        {
            _db = db;
            _resellerCredit = resellerCredit;
            _boma = boma;
            _bomaPayments = bomaPayments;
            _bomaReceipts = bomaReceipts;
            _logger = logger;
            _configuration = configuration;
        }

        /// <summary>
        /// Called before the payment completes. We always accept - rejecting
        /// here would bounce the customer's payment entirely, and an
        /// unmatched reference is better handled as an Unreconciled row after
        /// the fact than by refusing money at the point of payment.
        /// </summary>
        [HttpPost("validate")]
        [RequestSizeLimit(64 * 1024)]
        public IActionResult Validate(string secret, [FromBody] JsonElement payload)
        {
            if (!SecretMatches(secret)) return NotFound();
            return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
        }

        /// <summary>
        /// Called after the payment has already completed. The money has
        /// moved; this endpoint's job is to record it and credit the right
        /// tenant, or hold it visibly if the reference does not match one.
        /// </summary>
        [HttpPost("confirm")]
        [RequestSizeLimit(64 * 1024)]
        public async Task<IActionResult> Confirm(string secret, [FromBody] JsonElement payload)
        {
            if (!SecretMatches(secret)) return NotFound();

            string? transId = null;

            try
            {
                transId = GetString(payload, "TransID");
                var billRefNumber = GetString(payload, "BillRefNumber")?.Trim();
                var amount = GetDecimal(payload, "TransAmount");
                var businessShortCode = GetString(payload, "BusinessShortCode");

                var expectedShortCode = new string((_configuration["Mpesa:ShortCode"] ?? string.Empty)
                    .Where(char.IsAsciiDigit).ToArray());
                var receivedShortCode = new string((businessShortCode ?? string.Empty)
                    .Where(char.IsAsciiDigit).ToArray());
                if (amount <= 0 || amount > 50_000_000m)
                {
                    _logger.LogWarning("Rejected C2B confirmation with invalid amount.");
                    return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
                }

                var isBomaPaybill = !string.IsNullOrEmpty(receivedShortCode) &&
                    await _boma.Properties.AsNoTracking().AnyAsync(p =>
                        p.MpesaPaybill == receivedShortCode &&
                        _boma.CompanySettings.Any(s => s.CompanyId == p.CompanyId && s.EnableMpesaRentReconciliation));
                if ((string.IsNullOrEmpty(expectedShortCode) || receivedShortCode != expectedShortCode) && !isBomaPaybill)
                {
                    _logger.LogWarning("Rejected C2B confirmation with an unconfigured PayBill code.");
                    return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
                }

                // Safaricom masks this number for C2B; keep it for display only.
                var maskedPhone = GetString(payload, "MSISDN") ?? "";

                if (string.IsNullOrWhiteSpace(transId))
                {
                    _logger.LogWarning("C2B confirmation received with no transaction ID.");
                    return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
                }

                // IDEMPOTENCY for the C2B path: Safaricom can retry this call.
                // TransID is unique per payment, so a transaction already
                // recorded against it is never processed twice.
                if (await _db.MpesaTransactions.AnyAsync(t => t.TransId == transId))
                {
                    _logger.LogInformation("Duplicate C2B confirmation for TransID {Id}. Ignored.", transId);
                    return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
                }

                var normalizedReference = UnitReferences.Normalize(billRefNumber);
                var normalizedShortCode = new string((businessShortCode ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
                var bomaUnits = string.IsNullOrWhiteSpace(normalizedReference) || string.IsNullOrWhiteSpace(normalizedShortCode)
                    ? new List<BomaC2BUnit>()
                    : (await _boma.Units.AsNoTracking()
                        .Where(u => u.AccountReference == normalizedReference
                            && u.Property.MpesaPaybill == normalizedShortCode
                            && _boma.CompanySettings.Any(s => s.CompanyId == u.Property.CompanyId && s.EnableMpesaRentReconciliation))
                        .Select(u => new { UnitId = u.Id, CompanyId = u.Property.CompanyId })
                        .Take(2).ToListAsync())
                        .Select(u => new BomaC2BUnit(u.UnitId, u.CompanyId)).ToList();
                var bomaUnit = bomaUnits.Count == 1 ? bomaUnits[0] : null;
                var account = bomaUnits.Count == 0 && !string.IsNullOrWhiteSpace(billRefNumber)
                    ? await _db.SmsAccounts.FirstOrDefaultAsync(a => a.PaybillAccountRef == billRefNumber)
                    : null;

                var transaction = new MpesaTransaction
                {
                    CompanyId = bomaUnit?.CompanyId ?? account?.CompanyId,
                    Source = MpesaTransactionSource.C2B,
                    PhoneNumber = maskedPhone,
                    AmountKes = amount,
                    TransId = transId,
                    MpesaReceiptNumber = transId,
                    AccountReference = billRefNumber,
                    // Even when a match is found, C2B still starts as
                    // PaymentReceivedCreditPending rather than Completed -
                    // crediting has not happened yet, and this state is what
                    // makes that visible if the Advanta call fails below.
                    Status = bomaUnit != null
                        ? MpesaTransactionStatus.PaymentReceivedCreditPending
                        : account != null
                        ? MpesaTransactionStatus.PaymentReceivedCreditPending
                        : MpesaTransactionStatus.Unreconciled
                };

                _db.MpesaTransactions.Add(transaction);
                await _db.SaveChangesAsync();

                if (bomaUnits.Count > 1)
                {
                    transaction.CompanyId = null;
                    transaction.Status = MpesaTransactionStatus.Unreconciled;
                    transaction.ResultDescription = "Account reference and PayBill match more than one Boma unit; manual reconciliation is required.";
                    await _db.SaveChangesAsync();
                    _logger.LogWarning("C2B payment {TransId} matched multiple Boma units on PayBill {Paybill}; held unreconciled.", transId, normalizedShortCode);
                    return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
                }

                if (bomaUnit != null)
                {
                    var activeLeases = await _boma.Leases.AsNoTracking()
                        .Where(l => l.UnitId == bomaUnit.UnitId && l.IsActive)
                        .Select(l => l.Id).Take(2).ToListAsync();
                    if (activeLeases.Count != 1)
                    {
                        transaction.Status = MpesaTransactionStatus.Unreconciled;
                        transaction.ResultDescription = activeLeases.Count == 0
                            ? "PayBill and unit matched, but the unit has no active lease. Manual reconciliation is required."
                            : "The unit has multiple active leases. Manual reconciliation is required.";
                        await _db.SaveChangesAsync();
                        return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
                    }

                    try
                    {
                        var posted = await _bomaPayments.RecordAsync(new RecordPaymentRequest
                        {
                            CompanyId = bomaUnit.CompanyId,
                            LeaseId = activeLeases[0],
                            Amount = amount,
                            Method = PaymentMethod.Mpesa,
                            ReceivedDate = DateTime.UtcNow.Date,
                            ExternalReference = transId,
                            AccountReference = normalizedReference,
                            PayerName = JoinPayerName(payload),
                            Notes = "Automatically reconciled from Safaricom C2B confirmation."
                        });

                        if (!posted.Success)
                        {
                            transaction.Status = MpesaTransactionStatus.Unreconciled;
                            transaction.ResultDescription = $"Payment received but Boma reconciliation failed: {posted.Message}";
                            await _db.SaveChangesAsync();
                            _logger.LogError("C2B payment {TransId} matched Boma company {CompanyId}, but posting failed: {Message}",
                                transId, bomaUnit.CompanyId, posted.Message);
                            return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
                        }

                        transaction.Status = MpesaTransactionStatus.Completed;
                        transaction.CompletedAtUtc = DateTime.UtcNow;
                        transaction.ResultDescription = $"Boma payment reconciled as receipt {posted.ReceiptNumber}.";
                        await _db.SaveChangesAsync();

                        try
                        {
                            await _bomaReceipts.SendAsync(bomaUnit.CompanyId, posted.PaymentId!.Value, ct: CancellationToken.None);
                        }
                        catch (Exception receiptError)
                        {
                            _logger.LogError(receiptError, "Boma C2B payment {TransId} posted, but receipt sending failed.", transId);
                        }
                    }
                    catch (Exception postingError)
                    {
                        transaction.Status = MpesaTransactionStatus.Unreconciled;
                        transaction.ResultDescription = "Payment received but automatic Boma reconciliation failed; manual review is required.";
                        await _db.SaveChangesAsync();
                        _logger.LogError(postingError, "C2B Boma payment {TransId} could not be posted.", transId);
                    }

                    return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
                }

                if (account == null)
                {
                    _logger.LogWarning(
                        "C2B payment {TransId} for {Amount} KES has no matching tenant " +
                        "(reference '{Ref}'). Held as Unreconciled for manual matching.",
                        transId, amount, billRefNumber);

                    return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
                }

                await CreditAccountAsync(transaction, account);

                return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
            }
            catch (Exception ex)
            {
                // Confirmation always returns success regardless - the payment
                // has already happened on Safaricom's side by the time this
                // fires, so there is nothing to "reject". Logged loudly so a
                // parsing failure does not vanish unnoticed.
                _logger.LogError(ex,
                    "Failed to process C2B confirmation for TransID {Id}.", transId);
                return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
            }
        }

        /// <summary>
        /// Credits the matched SMS account and records the ledger entry.
        /// </summary>
        private async Task CreditAccountAsync(MpesaTransaction transaction, SmsAccount account)
        {
            if (string.IsNullOrWhiteSpace(account.AdvantaChildId))
            {
                _logger.LogError(
                    "C2B payment {TransId} matched company {CompanyId} but that account has no " +
                    "AdvantaChildId. Left as PaymentReceivedCreditPending for manual resolution.",
                    transaction.TransId, transaction.CompanyId);
                return;
            }

            var creditResult = await _resellerCredit.CreditAsync(account.AdvantaChildId, transaction.AmountKes);

            if (!creditResult.Success)
            {
                transaction.ResultDescription =
                    $"Payment received but Advanta crediting failed: {creditResult.Error}";
                await _db.SaveChangesAsync();

                _logger.LogError(
                    "Advanta crediting FAILED for C2B payment {TransId} ({Amount} KES, company {CompanyId}): {Error}. " +
                    "Left as PaymentReceivedCreditPending.",
                    transaction.TransId, transaction.AmountKes, transaction.CompanyId, creditResult.Error);
                return;
            }

            await using var dbTransaction = await _db.Database.BeginTransactionAsync();

            try
            {
                var unitsCredited = creditResult.SmsUnits ?? 0;

                account.UnitBalance += unitsCredited;

                _db.UnitTransactions.Add(new UnitTransaction
                {
                    SmsAccountId = account.Id,
                    Type = UnitTransactionType.Purchase,
                    Units = unitsCredited,
                    BalanceAfter = account.UnitBalance,
                    AmountKes = transaction.AmountKes,
                    SellRatePerUnit = unitsCredited > 0 ? transaction.AmountKes / unitsCredited : null,
                    ExternalReference = transaction.MpesaReceiptNumber,
                    Notes = $"M-Pesa Pay Bill top-up (TransID {transaction.TransId})"
                });

                transaction.Status = MpesaTransactionStatus.Completed;
                transaction.UnitsCredited = unitsCredited;
                transaction.CompletedAtUtc = DateTime.UtcNow;
                transaction.ResultDescription = "Payment received and units credited.";

                await _db.SaveChangesAsync();
                await dbTransaction.CommitAsync();

                _logger.LogInformation(
                    "C2B top-up complete: {Amount} KES -> {Units} units for company {CompanyId}, TransID {TransId}.",
                    transaction.AmountKes, unitsCredited, transaction.CompanyId, transaction.TransId);
            }
            catch (Exception ex)
            {
                await dbTransaction.RollbackAsync();

                _logger.LogCritical(ex,
                    "Advanta credited {Child} for C2B payment {TransId} but the local ledger write FAILED. " +
                    "Advanta and the local ledger are now out of sync - requires urgent manual reconciliation.",
                    account.AdvantaChildId, transaction.TransId);
            }
        }

        private static string? GetString(JsonElement payload, string name) =>
            payload.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null
                ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString()
                : null;

        private static string? JoinPayerName(JsonElement payload) => string.Join(" ",
            new[] { GetString(payload, "FirstName"), GetString(payload, "MiddleName"), GetString(payload, "LastName") }
                .Where(value => !string.IsNullOrWhiteSpace(value)));

        private static decimal GetDecimal(JsonElement payload, string name) =>
            payload.TryGetProperty(name, out var v) && v.TryGetDecimal(out var d) ? d : 0m;

        private bool SecretMatches(string supplied)
        {
            var expected = _configuration["Mpesa:CallbackSecret"];
            if (string.IsNullOrWhiteSpace(expected) || expected.Length < 32 || string.IsNullOrEmpty(supplied)) return false;
            var suppliedBytes = Encoding.UTF8.GetBytes(supplied);
            var expectedBytes = Encoding.UTF8.GetBytes(expected);
            return suppliedBytes.Length == expectedBytes.Length &&
                CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes);
        }

        private sealed record BomaC2BUnit(int UnitId, int CompanyId);
    }
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services.Payments;


namespace BomaFiti.Areas.Communications.Controllers
{
    /// <summary>
    /// Applies STK results to the matching pending top-up. Daraja does not
    /// sign callbacks, so the registered URL includes a private path token.
    /// </summary>
    [Area("Communications")]
    [Route("api/mpesa/{secret}")]
    [ApiController]
    [AllowAnonymous]
    public class MpesaCallbackController : ControllerBase
    {
        private readonly BomaPlatformDbContext _db;
        private readonly IResellerCreditService _resellerCredit;
        private readonly ILogger<MpesaCallbackController> _logger;
        private readonly IConfiguration _configuration;

        public MpesaCallbackController(
            BomaPlatformDbContext db,
            IResellerCreditService resellerCredit,
            ILogger<MpesaCallbackController> logger,
            IConfiguration configuration)
        {
            _db = db;
            _resellerCredit = resellerCredit;
            _logger = logger;
            _configuration = configuration;
        }

        [HttpPost("callback")]
        [RequestSizeLimit(64 * 1024)]
        public async Task<IActionResult> Callback(string secret, [FromBody] JsonElement payload)
        {
            var expectedSecret = _configuration["Mpesa:CallbackSecret"];
            if (!SecretMatches(secret, expectedSecret)) return NotFound();

            string? checkoutRequestId = null;

            try
            {
                var stkCallback = payload
                    .GetProperty("Body")
                    .GetProperty("stkCallback");

                checkoutRequestId = stkCallback.GetProperty("CheckoutRequestID").GetString();
                var resultCode = stkCallback.GetProperty("ResultCode").GetInt32();
                var resultDesc = stkCallback.GetProperty("ResultDesc").GetString();

                if (checkoutRequestId == null)
                {
                    _logger.LogWarning("M-Pesa callback with no CheckoutRequestID. Ignored.");
                    return Ok(); // Always 200 - see class remarks.
                }

                var transaction = await _db.MpesaTransactions
                    .FirstOrDefaultAsync(t => t.CheckoutRequestId == checkoutRequestId);

                if (transaction == null)
                {
                    // No matching Pending row means this callback either does
                    // not correspond to a payment we initiated, or arrived for
                    // a transaction that has since been purged. Either way,
                    // there is nothing safe to credit against.
                    _logger.LogWarning(
                        "M-Pesa callback for unknown CheckoutRequestID {Id}. Ignored.", checkoutRequestId);
                    return Ok();
                }

                // IDEMPOTENCY: Safaricom can and does call back more than once
                // for the same payment. A transaction already past Pending has
                // already been handled - acknowledge and stop, rather than
                // crediting the account a second time.
                if (transaction.Status != MpesaTransactionStatus.Pending)
                {
                    _logger.LogInformation(
                        "Duplicate M-Pesa callback for {Id}, already {Status}. Ignored.",
                        checkoutRequestId, transaction.Status);
                    return Ok();
                }

                if (resultCode != 0)
                {
                    // Customer cancelled, entered the wrong PIN, or the
                    // request timed out. No money moved, so there is nothing
                    // to reconcile - just record why.
                    transaction.Status = MpesaTransactionStatus.Failed;
                    transaction.ResultDescription = resultDesc;
                    transaction.CompletedAtUtc = DateTime.UtcNow;
                    await _db.SaveChangesAsync();

                    _logger.LogInformation(
                        "M-Pesa payment failed for {Id}: {Desc}", checkoutRequestId, resultDesc);
                    return Ok();
                }

                // ---------- Payment confirmed. Extract the receipt details. ----------

                var metadata = stkCallback.GetProperty("CallbackMetadata").GetProperty("Item");
                string? receiptNumber = null;
                decimal amountPaid = transaction.AmountKes;

                foreach (var item in metadata.EnumerateArray())
                {
                    var name = item.GetProperty("Name").GetString();

                    if (name == "MpesaReceiptNumber" && item.TryGetProperty("Value", out var v))
                    {
                        receiptNumber = v.GetString();
                    }
                    else if (name == "Amount" && item.TryGetProperty("Value", out var a))
                    {
                        amountPaid = a.GetDecimal();
                    }
                }

                var expectedAmount = decimal.Ceiling(transaction.AmountKes);
                if (receiptNumber == null || amountPaid != expectedAmount)
                {
                    _logger.LogWarning("M-Pesa callback amount or receipt did not match pending checkout {Id}.", checkoutRequestId);
                    return Ok();
                }

                // Claim the pending row in one update. A repeated callback
                // cannot win this transition and credit the same payment twice.
                var claimed = await _db.MpesaTransactions
                    .Where(t => t.Id == transaction.Id && t.Status == MpesaTransactionStatus.Pending)
                    .ExecuteUpdateAsync(update => update
                        .SetProperty(t => t.MpesaReceiptNumber, receiptNumber)
                        .SetProperty(t => t.AmountKes, amountPaid)
                        .SetProperty(t => t.Status, MpesaTransactionStatus.PaymentReceivedCreditPending));

                if (claimed != 1) return Ok();

                await _db.Entry(transaction).ReloadAsync();

                await CreditAccountAsync(transaction);

                return Ok();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process M-Pesa callback for {Id}.", checkoutRequestId);
                return Ok(); // Still 200 - see class remarks.
            }
        }

        private static bool SecretMatches(string supplied, string? expected)
        {
            if (string.IsNullOrWhiteSpace(expected) || expected.Length < 32 || string.IsNullOrEmpty(supplied)) return false;
            var suppliedBytes = Encoding.UTF8.GetBytes(supplied);
            var expectedBytes = Encoding.UTF8.GetBytes(expected);
            return suppliedBytes.Length == expectedBytes.Length &&
                CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes);
        }

        /// <summary>
        /// Credits SMS units and records the balance change in one database transaction.
        /// </summary>
        private async Task CreditAccountAsync(MpesaTransaction transaction)
        {
            var account = await _db.SmsAccounts
                .FirstOrDefaultAsync(a => a.CompanyId == transaction.CompanyId);

            if (account == null || string.IsNullOrWhiteSpace(account.AdvantaChildId))
            {
                _logger.LogError(
                    "M-Pesa payment {Id} received for company {CompanyId} but no SMS account " +
                    "with an AdvantaChildId exists. Left as PaymentReceivedCreditPending for manual resolution.",
                    transaction.CheckoutRequestId, transaction.CompanyId);
                return;
            }

            var creditResult = await _resellerCredit.CreditAsync(account.AdvantaChildId, transaction.AmountKes);

            if (!creditResult.Success)
            {
                transaction.ResultDescription =
                    $"Payment received but Advanta crediting failed: {creditResult.Error}";
                await _db.SaveChangesAsync();

                _logger.LogError(
                    "Advanta crediting FAILED for M-Pesa payment {Id} ({Amount} KES, company {CompanyId}): {Error}. " +
                    "Transaction left as PaymentReceivedCreditPending - requires manual resolution.",
                    transaction.CheckoutRequestId, transaction.AmountKes, transaction.CompanyId, creditResult.Error);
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
                    // Advanta's actual conversion, derived from what they
                    // reported rather than assumed - if units is zero this
                    // correctly reflects that no rate could be computed,
                    // rather than dividing by zero or guessing 1:1.
                    SellRatePerUnit = unitsCredited > 0
                        ? transaction.AmountKes / unitsCredited
                        : null,
                    ExternalReference = transaction.MpesaReceiptNumber,
                    Notes = $"M-Pesa top-up via STK push (CheckoutRequestID {transaction.CheckoutRequestId})"
                });

                transaction.Status = MpesaTransactionStatus.Completed;
                transaction.UnitsCredited = unitsCredited;
                transaction.CompletedAtUtc = DateTime.UtcNow;
                transaction.ResultDescription = "Payment received and units credited.";

                await _db.SaveChangesAsync();
                await dbTransaction.CommitAsync();

                _logger.LogInformation(
                    "M-Pesa top-up complete: {Amount} KES -> {Units} units for company {CompanyId}, receipt {Receipt}.",
                    transaction.AmountKes, unitsCredited, transaction.CompanyId, transaction.MpesaReceiptNumber);
            }
            catch (Exception ex)
            {
                await dbTransaction.RollbackAsync();

                // Advanta has ALREADY credited the account at this point - the
                // API call succeeded. A failure here is a local database
                // problem, not a payment problem, but it still needs a human:
                // Advanta's balance and our ledger are now out of step until
                // this is reconciled manually.
                _logger.LogCritical(ex,
                    "Advanta credited {Child} for M-Pesa payment {Id} but the local ledger write FAILED. " +
                    "Advanta and the local ledger are now out of sync - requires urgent manual reconciliation.",
                    account.AdvantaChildId, transaction.CheckoutRequestId);
            }
        }
    }
}

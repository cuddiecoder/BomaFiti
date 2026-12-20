using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services.Payments;

namespace BomaFiti.Areas.SuperAdmin.Controllers
{
    /// <summary>
    /// Where the two failure states of M-Pesa top-up become visible and
    /// resolvable, rather than sitting only in logs:
    ///
    ///   PaymentReceivedCreditPending - the tenant is known, payment is
    ///     confirmed, but the Advanta credit call failed. Resolved by
    ///     retrying the same call.
    ///
    ///   Unreconciled - a C2B payment arrived whose account reference
    ///     matched no tenant. Resolved by a human picking the right company
    ///     and crediting manually.
    ///
    /// Both represent money Trustline has already received. Nothing here
    /// deletes a row - every transaction stays on record regardless of
    /// outcome, same principle as the append-only unit ledger.
    /// </summary>
    [Area("SuperAdmin")]
    [Authorize(Policy = "AreaAccess:account:mpesa-reconciliation")]
    public class MpesaReconciliationController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly IResellerCreditService _resellerCredit;
        private readonly UserManager<ApplicationUser> _userManager;

        public MpesaReconciliationController(
            BomaPlatformDbContext db,
            IResellerCreditService resellerCredit,
            UserManager<ApplicationUser> userManager)
        {
            _db = db;
            _resellerCredit = resellerCredit;
            _userManager = userManager;
        }

        public async Task<IActionResult> Index()
        {
            var pendingCredit = await _db.MpesaTransactions
                .Where(t => t.Status == MpesaTransactionStatus.PaymentReceivedCreditPending)
                .OrderBy(t => t.CreatedAtUtc)
                .ToListAsync();

            var unreconciled = await _db.MpesaTransactions
                .Where(t => t.Status == MpesaTransactionStatus.Unreconciled)
                .OrderBy(t => t.CreatedAtUtc)
                .ToListAsync();

            // Company names resolved separately since MpesaTransaction has no
            // navigation property to Company - CompanyId is nullable and the
            // relationship deliberately loose, since an Unreconciled row by
            // definition has no valid company to navigate to.
            var companyIds = pendingCredit.Where(t => t.CompanyId != null).Select(t => t.CompanyId!.Value)
                .Concat(unreconciled.Where(t => t.CompanyId != null).Select(t => t.CompanyId!.Value))
                .Distinct()
                .ToList();

            var companyNames = await _db.Companies
                .Where(c => companyIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name);

            ViewBag.CompanyNames = companyNames;
            ViewBag.Unreconciled = unreconciled;

            // Every active company, for the "match to company" dropdown on
            // Unreconciled rows.
            ViewBag.Companies = await _db.Companies
                .Where(c => c.IsActive)
                .OrderBy(c => c.Name)
                .ToListAsync();

            return View(pendingCredit);
        }

        /// <summary>
        /// Retries the Advanta credit call for a transaction stuck in
        /// PaymentReceivedCreditPending. Safe to call more than once - if
        /// crediting succeeds, the transaction moves to Completed and will no
        /// longer appear in this queue at all.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RetryCredit(int id)
        {
            var transaction = await _db.MpesaTransactions.FirstOrDefaultAsync(t => t.Id == id);

            if (transaction == null || transaction.Status != MpesaTransactionStatus.PaymentReceivedCreditPending)
            {
                TempData["StatusMessage"] = "That transaction is not awaiting a retry.";
                TempData["MailFailed"] = true;
                return RedirectToAction(nameof(Index));
            }

            if (transaction.CompanyId == null)
            {
                TempData["StatusMessage"] = "This transaction has no company attached - match it first.";
                TempData["MailFailed"] = true;
                return RedirectToAction(nameof(Index));
            }

            var account = await _db.SmsAccounts
                .FirstOrDefaultAsync(a => a.CompanyId == transaction.CompanyId);

            if (account == null || string.IsNullOrWhiteSpace(account.AdvantaChildId))
            {
                TempData["StatusMessage"] = "This company has no SMS account with an Advanta child ID configured.";
                TempData["MailFailed"] = true;
                return RedirectToAction(nameof(Index));
            }

            var creditResult = await _resellerCredit.CreditAsync(account.AdvantaChildId, transaction.AmountKes);

            if (!creditResult.Success)
            {
                transaction.ResultDescription = $"Retry failed: {creditResult.Error}";
                await _db.SaveChangesAsync();

                TempData["StatusMessage"] = $"Retry failed: {creditResult.Error}";
                TempData["MailFailed"] = true;
                return RedirectToAction(nameof(Index));
            }

            // Same transactional write as the callback path - the ledger
            // entry and the balance update happen together, or not at all.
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
                    Notes = $"M-Pesa top-up, manually retried (transaction #{transaction.Id})"
                });

                transaction.Status = MpesaTransactionStatus.Completed;
                transaction.UnitsCredited = unitsCredited;
                transaction.CompletedAtUtc = DateTime.UtcNow;
                transaction.ResultDescription = "Payment received and units credited (retried manually).";

                await _db.SaveChangesAsync();
                await dbTransaction.CommitAsync();

                TempData["StatusMessage"] = $"Credited {unitsCredited} units. Payment resolved.";
            }
            catch (Exception)
            {
                await dbTransaction.RollbackAsync();
                TempData["StatusMessage"] =
                    "Advanta credited the account but the local ledger write failed. " +
                    "This needs urgent manual reconciliation - check the balance directly on Advanta.";
                TempData["MailFailed"] = true;
            }

            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Attaches an Unreconciled C2B payment to the company someone
        /// identifies it as belonging to, then credits it - the same
        /// operation the automatic path does, just with the match supplied
        /// by a human instead of a PaybillAccountRef lookup.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MatchToCompany(int id, int companyId)
        {
            var transaction = await _db.MpesaTransactions.FirstOrDefaultAsync(t => t.Id == id);

            if (transaction == null || transaction.Status != MpesaTransactionStatus.Unreconciled)
            {
                TempData["StatusMessage"] = "That transaction is not awaiting reconciliation.";
                TempData["MailFailed"] = true;
                return RedirectToAction(nameof(Index));
            }

            var company = await _db.Companies.FirstOrDefaultAsync(c => c.Id == companyId);
            if (company == null)
            {
                TempData["StatusMessage"] = "Company not found.";
                TempData["MailFailed"] = true;
                return RedirectToAction(nameof(Index));
            }

            var user = await _userManager.GetUserAsync(User);

            transaction.CompanyId = companyId;
            transaction.Status = MpesaTransactionStatus.PaymentReceivedCreditPending;
            transaction.ReconciledByUserId = user?.Id;
            transaction.ResultDescription =
                $"Manually matched to {company.Name} by {user?.UserName ?? "an administrator"}.";

            await _db.SaveChangesAsync();

            TempData["StatusMessage"] = $"Matched to {company.Name}. Now retry crediting below.";
            return RedirectToAction(nameof(Index));
        }
    }
}

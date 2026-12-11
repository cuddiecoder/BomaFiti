using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.Communications.Controllers
{
    /// <summary>
    /// Airtime disbursement.
    ///
    /// Sits under the Communications module policy, but gated additionally on
    /// AirtimeEnabled - having Communications does not imply permission to
    /// move money, and the two are deliberately separate switches.
    ///
    /// Trustline's OWN airtime lives under SuperAdmin, because its credentials
    /// are on PlatformSettings rather than an SmsAccount row. Index and Send
    /// redirect there when the effective company is Trustline itself.
    /// </summary>
    [Area("Communications")]
    [Authorize(Policy = "ModuleAccess:communications")]
    [Authorize(Policy = "AreaAccess:communications:airtime")]
    public class AirtimeController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly IAirtimeService _airtimeService;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly UserManager<ApplicationUser> _userManager;

        public AirtimeController(
            BomaPlatformDbContext db,
            IAirtimeService airtimeService,
            ICurrentCompanyContext companyContext,
            UserManager<ApplicationUser> userManager)
        {
            _db = db;
            _airtimeService = airtimeService;
            _companyContext = companyContext;
            _userManager = userManager;
        }

        private async Task<SmsAccount?> LoadAccountAsync(int companyId)
        {
            var company = await _db.Companies.FindAsync(companyId);
            ViewBag.CompanyName = company?.Name;

            return await _db.SmsAccounts.FirstOrDefaultAsync(a => a.CompanyId == companyId);
        }

        /// <summary>
        /// True when the company is Trustline itself. Trustline's airtime
        /// credentials live on PlatformSettings rather than its own SmsAccount
        /// row, so this tenant-facing page can never show anything useful for
        /// it - the real pages are under SuperAdmin.
        /// </summary>
        private async Task<bool> IsTrustlineAsync(int companyId)
        {
            var trustlineId = await _db.Companies
                .Where(c => c.Slug == BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug)
                .Select(c => c.Id)
                .FirstOrDefaultAsync();

            return trustlineId != 0 && companyId == trustlineId;
        }

        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            if (await IsTrustlineAsync(companyId.Value))
            {
                return RedirectToAction("Index", "Airtime", new { area = "SuperAdmin" });
            }

            var account = await LoadAccountAsync(companyId.Value);

            var recent = await _db.AirtimeDisbursements
                .Where(d => d.CompanyId == companyId)
                .OrderByDescending(d => d.CreatedAtUtc)
                .Take(50)
                .ToListAsync();

            // Totals over 30 days rather than all time, for the same reason as
            // the SMS dashboard - a lifetime figure stops being a signal.
            var since = DateTime.UtcNow.AddDays(-30);

            ViewBag.DisbursedLast30 = await _db.AirtimeDisbursements
                .Where(d => d.CompanyId == companyId && d.CreatedAtUtc >= since)
                .SumAsync(d => d.AcceptedAmountKes);

            ViewBag.RecipientsLast30 = await _db.AirtimeDisbursements
                .Where(d => d.CompanyId == companyId && d.CreatedAtUtc >= since)
                .SumAsync(d => d.AcceptedCount);

            ViewBag.AirtimeEnabled = account?.AirtimeEnabled ?? false;
            ViewBag.CredentialsConfigured = account != null
                && !string.IsNullOrWhiteSpace(account.AirtimeAppKey)
                && !string.IsNullOrWhiteSpace(account.AirtimeAppToken);

            return View(recent);
        }

        [HttpGet]
        [Authorize(Policy = "AreaAccess:communications:airtime:write")]
        public async Task<IActionResult> Send()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            if (await IsTrustlineAsync(companyId.Value))
            {
                return RedirectToAction("Send", "Airtime", new { area = "SuperAdmin" });
            }

            var account = await LoadAccountAsync(companyId.Value);

            return View(new SendAirtimeViewModel
            {
                AirtimeEnabled = account?.AirtimeEnabled ?? false,
                CredentialsConfigured = account != null
                    && !string.IsNullOrWhiteSpace(account.AirtimeAppKey)
                    && !string.IsNullOrWhiteSpace(account.AirtimeAppToken)
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Send(SendAirtimeViewModel model, CancellationToken cancellationToken)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            if (await IsTrustlineAsync(companyId.Value))
            {
                return RedirectToAction("Send", "Airtime", new { area = "SuperAdmin" });
            }

            var account = await LoadAccountAsync(companyId.Value);

            model.AirtimeEnabled = account?.AirtimeEnabled ?? false;
            model.CredentialsConfigured = account != null
                && !string.IsNullOrWhiteSpace(account.AirtimeAppKey)
                && !string.IsNullOrWhiteSpace(account.AirtimeAppToken);

            if (!ModelState.IsValid) return View(model);

            var parsed = _airtimeService.Parse(model.Recipients);

            if (parsed.Errors.Any())
            {
                // ALL errors are shown, not a truncated sample. With money
                // involved, a partially-corrected list is worse than none -
                // someone fixing three of five bad lines and sending anyway
                // would disburse a list they believe is clean.
                ModelState.AddModelError(string.Empty,
                    "Fix these lines before sending - nothing has been disbursed:");

                foreach (var err in parsed.Errors)
                {
                    ModelState.AddModelError(string.Empty, err);
                }

                return View(model);
            }

            if (parsed.Valid.Count == 0)
            {
                ModelState.AddModelError(string.Empty, "No valid recipients found.");
                return View(model);
            }

            // The typed confirmation is verified SERVER-SIDE. Checking it only
            // in JavaScript would make it decorative - the whole point is that
            // the person read the total, so the server must be the one that
            // decides they did.
            if (model.ConfirmedTotal == null)
            {
                ModelState.AddModelError(nameof(model.ConfirmedTotal),
                    $"Type the total amount (KES {parsed.TotalAmount:N2}) to confirm.");
                return View(model);
            }

            if (model.ConfirmedTotal != parsed.TotalAmount)
            {
                ModelState.AddModelError(nameof(model.ConfirmedTotal),
                    $"The confirmation does not match. The total is KES {parsed.TotalAmount:N2}, " +
                    $"but you entered KES {model.ConfirmedTotal:N2}. Check the list before sending.");
                return View(model);
            }

            var user = await _userManager.GetUserAsync(User);

            var outcome = await _airtimeService.SendAsync(
                companyId.Value, user?.Id, parsed.Valid, model.Name,
                cancellationToken: cancellationToken);

            if (!outcome.Success)
            {
                ModelState.AddModelError(string.Empty, outcome.Error ?? "The disbursement failed.");

                // The record still exists even on failure, so the user is
                // pointed at it rather than left wondering whether anything
                // happened.
                if (outcome.Disbursement != null)
                {
                    TempData["FailedDisbursementId"] = outcome.Disbursement.Id;
                }

                return View(model);
            }

            TempData["StatusMessage"] = outcome.RejectedCount > 0
                ? $"Disbursed KES {outcome.AcceptedAmount:N2} to {outcome.AcceptedCount} recipient(s). {outcome.RejectedCount} were rejected."
                : $"Disbursed KES {outcome.AcceptedAmount:N2} to {outcome.AcceptedCount} recipient(s).";

            return RedirectToAction(nameof(Detail), new { id = outcome.Disbursement!.Id });
        }

        /// <summary>
        /// Live parse and total, called as the user types. Pure - nothing is
        /// sent or stored.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Preview([FromForm] string? recipients)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var parsed = _airtimeService.Parse(recipients);

            return Json(new
            {
                validCount = parsed.Valid.Count,
                errorCount = parsed.Errors.Count,
                errors = parsed.Errors.Take(10),
                total = parsed.TotalAmount
            });
        }

        public async Task<IActionResult> Detail(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await LoadAccountAsync(companyId.Value);

            var disbursement = await _db.AirtimeDisbursements
                .Include(d => d.Recipients)
                .FirstOrDefaultAsync(d => d.Id == id && d.CompanyId == companyId);

            if (disbursement == null) return NotFound();

            return View(disbursement);
        }
    }
}
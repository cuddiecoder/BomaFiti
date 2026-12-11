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

namespace BomaFiti.Areas.SuperAdmin.Controllers
{
    /// <summary>
    /// Airtime disbursement on TRUSTLINE'S OWN account - not a tenant's.
    ///
    /// Structurally a twin of Areas/Communications/Controllers/AirtimeController,
    /// but reads credentials from PlatformSettings rather than a tenant's
    /// SmsAccount, and sends via IAirtimeService's credentialsOverride
    /// parameter rather than letting the service look up an account by
    /// companyId. Disbursement records still get CompanyId = Boma Fiti's own
    /// company row, so they show up in history exactly like a tenant's would.
    ///
    /// There is no separate "enabled" switch here, unlike tenants - if
    /// Trustline has filled in its own App-Key/App-Token, it is enabled.
    /// Gating this on something else would be gating Trustline's access to
    /// its own credentials.
    /// </summary>
    [Area("SuperAdmin")]
    [Authorize(Roles = AppRoles.SuperAdmin)]
    public class AirtimeController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly IAirtimeService _airtimeService;
        private readonly IPlatformSettingsService _settingsService;
        private readonly UserManager<ApplicationUser> _userManager;

        public AirtimeController(
            BomaPlatformDbContext db,
            IAirtimeService airtimeService,
            IPlatformSettingsService settingsService,
            UserManager<ApplicationUser> userManager)
        {
            _db = db;
            _airtimeService = airtimeService;
            _settingsService = settingsService;
            _userManager = userManager;
        }

        private async Task<int> GetBomaPlatformCompanyIdAsync()
        {
            var company = await _db.Companies
                .FirstOrDefaultAsync(c => c.Slug == BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug);

            return company?.Id ?? 0;
        }

        public async Task<IActionResult> Index()
        {
            var companyId = await GetBomaPlatformCompanyIdAsync();
            var settings = await _settingsService.GetAsync();

            var recent = await _db.AirtimeDisbursements
                .Where(d => d.CompanyId == companyId)
                .OrderByDescending(d => d.CreatedAtUtc)
                .Take(50)
                .ToListAsync();

            var since = DateTime.UtcNow.AddDays(-30);

            ViewBag.DisbursedLast30 = await _db.AirtimeDisbursements
                .Where(d => d.CompanyId == companyId && d.CreatedAtUtc >= since)
                .SumAsync(d => d.AcceptedAmountKes);

            ViewBag.RecipientsLast30 = await _db.AirtimeDisbursements
                .Where(d => d.CompanyId == companyId && d.CreatedAtUtc >= since)
                .SumAsync(d => d.AcceptedCount);

            ViewBag.CredentialsConfigured =
                !string.IsNullOrWhiteSpace(settings.AirtimeAppKey)
                && !string.IsNullOrWhiteSpace(settings.AirtimeAppToken);

            return View(recent);
        }

        [HttpGet]
        public async Task<IActionResult> Send()
        {
            var settings = await _settingsService.GetAsync();

            return View(new SendAirtimeViewModel
            {
                CredentialsConfigured =
                    !string.IsNullOrWhiteSpace(settings.AirtimeAppKey)
                    && !string.IsNullOrWhiteSpace(settings.AirtimeAppToken)
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Send(SendAirtimeViewModel model, CancellationToken cancellationToken)
        {
            var settings = await _settingsService.GetAsync(cancellationToken);

            model.CredentialsConfigured =
                !string.IsNullOrWhiteSpace(settings.AirtimeAppKey)
                && !string.IsNullOrWhiteSpace(settings.AirtimeAppToken);

            if (!ModelState.IsValid) return View(model);

            if (!model.CredentialsConfigured)
            {
                ModelState.AddModelError(string.Empty,
                    "Airtime credentials have not been set up yet. Add them in Platform Settings first.");
                return View(model);
            }

            var parsed = _airtimeService.Parse(model.Recipients);

            if (parsed.Errors.Any())
            {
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

            var companyId = await GetBomaPlatformCompanyIdAsync();
            var user = await _userManager.GetUserAsync(User);

            var credentials = new AirtimeCredentials(settings.AirtimeAppKey!, settings.AirtimeAppToken!);

            var outcome = await _airtimeService.SendAsync(
                companyId, user?.Id, parsed.Valid, model.Name,
                credentialsOverride: credentials,
                cancellationToken: cancellationToken);

            if (!outcome.Success)
            {
                ModelState.AddModelError(string.Empty, outcome.Error ?? "The disbursement failed.");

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

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Preview([FromForm] string? recipients)
        {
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
            var companyId = await GetBomaPlatformCompanyIdAsync();

            var disbursement = await _db.AirtimeDisbursements
                .Include(d => d.Recipients)
                .FirstOrDefaultAsync(d => d.Id == id && d.CompanyId == companyId);

            if (disbursement == null) return NotFound();

            return View(disbursement);
        }
    }
}
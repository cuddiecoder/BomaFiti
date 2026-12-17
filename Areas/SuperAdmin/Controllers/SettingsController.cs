using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.SuperAdmin.Controllers
{
    /// <summary>
    /// Platform-level settings: Boma Fiti's own Advanta reseller account.
    ///
    /// SuperAdmin only, and deliberately so - these credentials can credit
    /// any child account on the platform, so this is the single most
    /// sensitive page in the application.
    /// </summary>
    [Area("SuperAdmin")]
    [Authorize(Roles = AppRoles.SuperAdmin)]
    public class SettingsController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly IPlatformSettingsService _settingsService;
        private readonly ISmsBalanceService _balanceService;

        public SettingsController(
            BomaPlatformDbContext db,
            IPlatformSettingsService settingsService,
            ISmsBalanceService balanceService)
        {
            _db = db;
            _settingsService = settingsService;
            _balanceService = balanceService;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var settings = await _settingsService.GetAsync();

            // Passed via ViewBag rather than the view model because it is not
            // an editable field - the secret is generated, never typed, so
            // binding it to a form input would invite someone to overwrite it
            // with something guessable.
            ViewBag.DlrWebhookSecret = settings.DlrWebhookSecret;

            return View(new PlatformSettingsViewModel
            {
                AdvantaBaseUrl = settings.AdvantaBaseUrl ?? string.Empty,
                AdvantaApiKey = settings.AdvantaApiKey ?? string.Empty,
                AdvantaPartnerId = settings.AdvantaPartnerId ?? string.Empty,
                AdvantaSenderId = settings.AdvantaSenderId,
                AirtimeAppKey = settings.AirtimeAppKey,
                AirtimeAppToken = settings.AirtimeAppToken,
                CostRatePerUnit = settings.CostRatePerUnit,
                ParentBalance = settings.ParentBalance,
                ParentBalanceCheckedAtUtc = settings.ParentBalanceCheckedAtUtc
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Index(PlatformSettingsViewModel model)
        {
            var settings = await _settingsService.GetAsync();

            model.ParentBalance = settings.ParentBalance;
            model.ParentBalanceCheckedAtUtc = settings.ParentBalanceCheckedAtUtc;

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            if (!Uri.TryCreate(model.AdvantaBaseUrl, UriKind.Absolute, out var baseUri) ||
                (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            {
                ModelState.AddModelError(nameof(model.AdvantaBaseUrl),
                    "Enter a complete URL starting with http:// or https://.");
                return View(model);
            }

            settings.AdvantaBaseUrl = baseUri.ToString().TrimEnd('/');
            settings.AdvantaApiKey = model.AdvantaApiKey.Trim();
            settings.AdvantaPartnerId = model.AdvantaPartnerId.Trim();
            settings.AdvantaSenderId = model.AdvantaSenderId?.Trim();
            settings.AirtimeAppKey = model.AirtimeAppKey?.Trim();
            settings.AirtimeAppToken = model.AirtimeAppToken?.Trim();
            settings.CostRatePerUnit = model.CostRatePerUnit;
            settings.UpdatedAtUtc = DateTime.UtcNow;

            await _db.SaveChangesAsync();

            await SyncTrustlineSmsAccountAsync(settings);

            TempData["StatusMessage"] = "Platform settings saved.";
            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Calls Advanta's getbalance with the stored credentials and reports
        /// exactly what came back.
        ///
        /// This exists because "did I type the API key correctly" is otherwise
        /// only discoverable by attempting a real send and having it fail -
        /// a slow and expensive way to find a typo. A balance check is
        /// read-only and costs nothing, which makes it the right way to prove
        /// credentials work.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TestConnection(CancellationToken cancellationToken)
        {
            var result = await _balanceService.RefreshParentBalanceAsync(cancellationToken);

            if (result.Success)
            {
                // Keep Boma Fiti's own SmsAccount row in step with the freshly
                // fetched parent balance, so its Communications module and its
                // row in the accounts list both show the current figure.
                var settings = await _settingsService.GetAsync(cancellationToken);
                await SyncTrustlineSmsAccountAsync(settings);
            }

            TempData["StatusMessage"] = result.Success
                ? $"Connected successfully. Parent balance: {result.Balance:N2} units."
                : $"Connection failed: {result.Error}";

            TempData["TestSucceeded"] = result.Success;

            return RedirectToAction(nameof(Index));
        }
        /// <summary>
        /// Generates a new webhook secret, invalidating the old URL.
        ///
        /// Regenerating means Advanta must be reconfigured with the new URL -
        /// until that happens, delivery reports stop arriving. That is the
        /// intended behaviour for a rotation, but it makes this a deliberate
        /// action rather than something to do casually.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RegenerateWebhookSecret()
        {
            var settings = await _settingsService.GetAsync();

            // URL-safe base64 of 24 random bytes: unguessable, and no
            // characters needing escaping in a path segment.
            var bytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(24);
            settings.DlrWebhookSecret = Convert.ToBase64String(bytes)
                .Replace("+", "-").Replace("/", "_").TrimEnd('=');

            settings.UpdatedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            TempData["StatusMessage"] =
                "New webhook URL generated. Update it in Advanta's Partners settings, " +
                "or delivery reports will stop arriving.";

            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Creates or updates Boma Fiti's own SmsAccount from the reseller
        /// credentials in Platform Settings.
        ///
        /// WHY THIS ROW EXISTS:
        /// Trustline sends SMS under its own sender ID, and doing that through
        /// the same code path as any tenant means the send pipeline needs an
        /// SmsAccount to read credentials from. Mirroring the settings into a
        /// row avoids scattering "is this Trustline?" checks through every
        /// controller that touches an account.
        ///
        /// WHAT THIS ROW IS NOT:
        /// Trustline is the RESELLER, not a peer tenant. Its balance is the
        /// pool that every tenant credit is drawn from. Anywhere that
        /// aggregates "all tenants", this row must be EXCLUDED - including it
        /// would double count the parent pool alongside the children it funds.
        ///
        /// The sync is deliberately ONE-DIRECTIONAL: Platform Settings is the
        /// source, this row is derived. Editing the row directly would create
        /// two competing versions of the same credentials.
        ///
        /// Identified by the seeded slug rather than by name or ID, since the
        /// slug is the one identifier guaranteed stable by the seeder.
        /// </summary>
        private async Task SyncTrustlineSmsAccountAsync(PlatformSettings settings)
        {
            var trustline = await _db.Companies
                .FirstOrDefaultAsync(c => c.Slug == BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug);

            if (trustline == null)
            {
                // Nothing to sync to. Not an error worth surfacing - the
                // seeder creates this company on startup, so its absence
                // means something else has already gone wrong.
                return;
            }

            var account = await _db.SmsAccounts
                .FirstOrDefaultAsync(a => a.CompanyId == trustline.Id);

            if (account == null)
            {
                account = new SmsAccount
                {
                    CompanyId = trustline.Id,
                    UnitBalance = 0m
                };
                _db.SmsAccounts.Add(account);
            }

            account.AdvantaBaseUrl = settings.AdvantaBaseUrl;
            account.AdvantaApiKey = settings.AdvantaApiKey;
            account.AdvantaPartnerId = settings.AdvantaPartnerId;
            account.AdvantaChildId = settings.AdvantaSenderId;
            account.SenderId = settings.AdvantaSenderId ?? string.Empty;

            // Trustline buys at cost and nothing sells to it, so its "sell
            // rate" is simply its own cost rate - recorded for completeness
            // rather than because anything charges against it.
            account.SellRatePerUnit = settings.CostRatePerUnit;

            account.IsActive = true;

            // The parent balance already fetched into Platform Settings is
            // copied across, so Trustline's row shows a real figure straight
            // away rather than "never checked" until someone refreshes it.
            account.AdvantaReportedBalance = settings.ParentBalance;
            account.AdvantaBalanceCheckedAtUtc = settings.ParentBalanceCheckedAtUtc;

            await _db.SaveChangesAsync();
        }
    }
}

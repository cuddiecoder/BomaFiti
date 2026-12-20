using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.Communications.Controllers
{
    /// <summary>
    /// Bulk SMS UI for a tenant company.
    ///
    /// ACCESS CONTROL - note the policy on the class:
    /// [Authorize(Policy = "ModuleAccess:boma")] enforces BOTH
    /// layers in one attribute: the company must have Communications enabled,
    /// AND the specific signed-in user must have been granted it (unless they
    /// are an Owner, who gets everything their company has). A SuperAdmin
    /// in "Acting As" support mode passes it too.
    ///
    /// Without this attribute, hiding the sidebar link would be the only thing
    /// preventing access - and a hidden link is not access control, since URLs
    /// can simply be typed.
    ///
    /// TENANT ISOLATION:
    /// Every action derives CompanyId from ICurrentCompanyContext, never from
    /// a route or form value. A company ID accepted from the client would let
    /// anyone send SMS billed to another tenant.
    /// </summary>
    [Area("Communications")]
    [Authorize(Policy = "ModuleAccess:boma")]
    public class SmsController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly ISmsSendService _smsService;
        private readonly ISmsBalanceService _balanceService;
        private readonly IRecipientResolver _recipientResolver;
        private readonly IAdvantaSmsClient _gateway;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly CustomSmsGatewaySettingsProtector _customSettingsProtector;

        public SmsController(
            BomaPlatformDbContext db,
            ISmsSendService smsService,
            ISmsBalanceService balanceService,
            IRecipientResolver recipientResolver,
            IAdvantaSmsClient gateway,
            ICurrentCompanyContext companyContext,
            UserManager<ApplicationUser> userManager,
            CustomSmsGatewaySettingsProtector customSettingsProtector)
        {
            _db = db;
            _smsService = smsService;
            _balanceService = balanceService;
            _recipientResolver = recipientResolver;
            _gateway = gateway;
            _companyContext = companyContext;
            _userManager = userManager;
            _customSettingsProtector = customSettingsProtector;
        }

        /// <summary>
        /// Loads the company's SMS account and populates the ViewBag values
        /// the Communications views need.
        ///
        /// Shows the ADVANTA-reported balance, not the ledger figure - only
        /// the former reflects what can actually be spent, and showing a
        /// tenant a ledger number they cannot spend would be actively
        /// misleading. The timestamp is exposed alongside it so the UI can be
        /// honest about how current the figure is.
        /// </summary>
        private async Task<SmsAccount?> LoadAccountAsync(int companyId)
        {
            var company = await _db.Companies.FindAsync(companyId);
            ViewBag.CompanyName = company?.Name;

            var account = await _db.SmsAccounts
                .FirstOrDefaultAsync(a => a.CompanyId == companyId);

            ViewBag.UnitBalance = account?.AdvantaReportedBalance ?? 0m;
            ViewBag.BalanceCheckedAtUtc = account?.AdvantaBalanceCheckedAtUtc;
            ViewBag.SenderId = account?.SenderId;

            return account;
        }

        /// <summary>
        /// Module landing page: balance, sender ID, recent campaigns.
        /// </summary>
        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var account = await LoadAccountAsync(companyId.Value);

            var recentCampaigns = await _db.SmsCampaigns
                .Where(c => c.CompanyId == companyId)
                .OrderByDescending(c => c.CreatedAtUtc)
                .Take(10)
                .ToListAsync();

            // Totals are computed over the last 30 days rather than all time,
            // because "messages sent" as a lifetime figure stops being a
            // useful signal once an account has been running a while.
            var since = DateTime.UtcNow.AddDays(-30);

            ViewBag.SentLast30Days = await _db.SmsMessages
                .CountAsync(m => m.CompanyId == companyId
                              && m.CreatedAtUtc >= since
                              && (m.Status == SmsDeliveryStatus.Sent || m.Status == SmsDeliveryStatus.Delivered));

            ViewBag.CampaignsLast30Days = await _db.SmsCampaigns
                .CountAsync(c => c.CompanyId == companyId && c.CreatedAtUtc >= since);

            ViewBag.IsProvisioned = account != null
                && !string.IsNullOrWhiteSpace(account.SenderId)
                && !string.IsNullOrWhiteSpace(account.AdvantaApiKey);

            return View(recentCampaigns);
        }

        /// <summary>
        /// Forces a balance refresh from Advanta.
        ///
        /// Exists because balances are otherwise only updated when a send
        /// happens - a tenant who has just topped up on Advanta's platform
        /// needs a way to see that immediately rather than waiting for their
        /// next send to reveal it.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RefreshBalance(CancellationToken cancellationToken)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var result = await _balanceService.RefreshTenantBalanceAsync(companyId.Value, cancellationToken);

            TempData["StatusMessage"] = result.Success
                ? $"Balance updated: {result.Balance:N0} units available."
                : $"Could not refresh the balance: {result.Error}";

            TempData["RefreshFailed"] = !result.Success;

            return RedirectToAction(nameof(Index));
        }

        // ==================== SINGLE ====================

        [HttpGet]
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> SendSingle()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var account = await LoadAccountAsync(companyId.Value);

            return View(new SendSingleSmsViewModel
            {
                CurrentBalance = account?.AdvantaReportedBalance ?? 0m,
                SenderId = account?.SenderId
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> SendSingle(SendSingleSmsViewModel model, CancellationToken cancellationToken)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var account = await LoadAccountAsync(companyId.Value);
            model.CurrentBalance = account?.AdvantaReportedBalance ?? 0m;
            model.SenderId = account?.SenderId;

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            // Validated strictly here, unlike bulk: with exactly one number
            // there is no "some were skipped" case, so a bad number is simply
            // an error the user should fix rather than something to report
            // alongside a partial success.
            var normalized = PhoneNumberNormalizer.Normalize(model.Mobile);

            if (!normalized.IsValid)
            {
                ModelState.AddModelError(nameof(model.Mobile), normalized.Error ?? "That number is not valid.");
                return View(model);
            }

            var user = await _userManager.GetUserAsync(User);

            var result = await _smsService.SendAsync(
                companyId.Value,
                user?.Id,
                model.Message,
                new[] { normalized.Normalized },
                SmsCampaignType.Single,
                campaignName: null,
                scheduledForUtc: null,
                cancellationToken);

            if (!result.Success)
            {
                ModelState.AddModelError(string.Empty, result.Error ?? "The message could not be sent.");
                return View(model);
            }

            TempData["StatusMessage"] =
                $"Sent to {PhoneNumberNormalizer.ToDisplayFormat(normalized.Normalized)}. " +
                $"{result.UnitsCharged:N0} unit(s) used.";

            return RedirectToAction(nameof(Campaign), new { id = result.Campaign!.Id });
        }

        // ==================== BULK ====================

        [HttpGet]
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> SendBulk()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var account = await LoadAccountAsync(companyId.Value);

            return View(new SendSmsViewModel
            {
                CurrentBalance = account?.AdvantaReportedBalance ?? 0m,
                SenderId = account?.SenderId
            });
        }

        /// <summary>
        /// Live estimate for the bulk composer. It only reads the active
        /// company's cached balance and never creates a campaign or changes
        /// SMS settings. The recipient list is normalized with the same
        /// server rules as the eventual send.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> Estimate(
            [FromForm] string? message,
            [FromForm] string? recipients,
            CancellationToken cancellationToken)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var rawRecipients = (recipients ?? string.Empty).Split(
                new[] { ',', ';', '\n', '\r', '\t', ' ' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var estimate = await _smsService.EstimateAsync(companyId.Value, message, rawRecipients);

            return Json(new
            {
                validRecipients = estimate.ValidRecipients,
                invalidRecipients = estimate.InvalidRecipients,
                segments = estimate.SegmentsPerRecipient,
                encoding = estimate.Encoding.ToString(),
                characters = estimate.CharacterCount,
                totalUnits = estimate.TotalUnits,
                balance = estimate.CurrentBalance,
                sufficient = estimate.HasSufficientBalance
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> SendBulk(SendSmsViewModel model, CancellationToken cancellationToken)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var account = await LoadAccountAsync(companyId.Value);
            model.CurrentBalance = account?.AdvantaReportedBalance ?? 0m;
            model.SenderId = account?.SenderId;

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var recipients = model.Recipients
                .Split(new[] { ',', ';', '\n', '\r', '\t', ' ' },
                       StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            var user = await _userManager.GetUserAsync(User);

            var result = await _smsService.SendAsync(
                companyId.Value,
                user?.Id,
                model.Message,
                recipients,
                SmsCampaignType.Bulk,
                model.CampaignName,
                scheduledForUtc: null,
                cancellationToken);

            if (!result.Success)
            {
                ModelState.AddModelError(string.Empty, result.Error ?? "The message could not be sent.");

                // Invalid numbers are surfaced individually rather than as a
                // count, so the user can find and fix the specific entries
                // rather than re-checking a list of 500.
                foreach (var invalid in result.InvalidNumbers.Take(10))
                {
                    ModelState.AddModelError(string.Empty, $"'{invalid.Original}' - {invalid.Error}");
                }

                if (result.InvalidNumbers.Count > 10)
                {
                    ModelState.AddModelError(string.Empty,
                        $"...and {result.InvalidNumbers.Count - 10} more invalid number(s).");
                }

                return View(model);
            }

            // A partially-successful send is reported honestly rather than as
            // a flat success - the user needs to know some did not go through.
            TempData["StatusMessage"] = result.RejectedCount > 0
                ? $"Sent to {result.AcceptedCount} recipient(s). {result.RejectedCount} were rejected. {result.UnitsCharged:N0} units used."
                : $"Sent to {result.AcceptedCount} recipient(s). {result.UnitsCharged:N0} units used.";

            return RedirectToAction(nameof(Campaign), new { id = result.Campaign!.Id });
        }

        // ==================== GROUP ====================

        [HttpGet]
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> SendGroup(CancellationToken cancellationToken)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var account = await LoadAccountAsync(companyId.Value);

            return View(new SendGroupSmsViewModel
            {
                AvailableGroups = await _recipientResolver.GetGroupsAsync(companyId.Value, cancellationToken),
                CurrentBalance = account?.AdvantaReportedBalance ?? 0m,
                SenderId = account?.SenderId
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> SendGroup(SendGroupSmsViewModel model, CancellationToken cancellationToken)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var account = await LoadAccountAsync(companyId.Value);
            model.AvailableGroups = await _recipientResolver.GetGroupsAsync(companyId.Value, cancellationToken);
            model.CurrentBalance = account?.AdvantaReportedBalance ?? 0m;
            model.SenderId = account?.SenderId;

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var resolved = await _recipientResolver.ResolveAsync(
                companyId.Value, model.SelectedGroupKeys, cancellationToken);

            if (resolved.Mobiles.Count == 0)
            {
                ModelState.AddModelError(string.Empty,
                    "None of the selected groups contain anyone with a usable phone number.");
                return View(model);
            }

            var user = await _userManager.GetUserAsync(User);

            var result = await _smsService.SendAsync(
                companyId.Value,
                user?.Id,
                model.Message,
                resolved.Mobiles,
                SmsCampaignType.Group,
                model.CampaignName,
                scheduledForUtc: null,
                cancellationToken);

            if (!result.Success)
            {
                ModelState.AddModelError(string.Empty, result.Error ?? "The message could not be sent.");
                return View(model);
            }

            // Skipped recipients are reported explicitly rather than folded
            // into the success message, because "sent to 12 people" when the
            // group has 30 members would leave the sender believing they
            // reached everyone.
            var message = $"Sent to {result.AcceptedCount} recipient(s). {result.UnitsCharged:N0} units used.";

            var skipped = resolved.SkippedNoNumber + resolved.SkippedInvalidNumber;
            if (skipped > 0)
            {
                message += $" {skipped} group member(s) were skipped - no usable phone number on record.";
            }

            if (result.RejectedCount > 0)
            {
                message += $" {result.RejectedCount} were rejected by the network.";
            }

            TempData["StatusMessage"] = message;

            return RedirectToAction(nameof(Campaign), new { id = result.Campaign!.Id });
        }

        /// <summary>
        /// Live recipient count and cost for the group send form.
        ///
        /// Resolves the groups server-side for the same reason the bulk
        /// estimate does: the count shown must be the count that actually
        /// sends, including de-duplication across overlapping groups, which
        /// the browser has no way to compute.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> EstimateGroup(
            [FromForm] string? message,
            [FromForm] List<string>? groupKeys,
            CancellationToken cancellationToken)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var resolved = await _recipientResolver.ResolveAsync(
                companyId.Value, groupKeys ?? new List<string>(), cancellationToken);

            var estimate = await _smsService.EstimateAsync(companyId.Value, message, resolved.Mobiles);

            return Json(new
            {
                recipients = resolved.Mobiles.Count,
                skipped = resolved.SkippedNoNumber + resolved.SkippedInvalidNumber,
                skippedNames = resolved.SkippedNames.Take(10),
                segments = estimate.SegmentsPerRecipient,
                encoding = estimate.Encoding.ToString(),
                characters = estimate.CharacterCount,
                totalUnits = estimate.TotalUnits,
                balance = estimate.CurrentBalance,
                sufficient = estimate.HasSufficientBalance
            });
        }

        /// <summary>
        /// Outbox: every campaign this company has sent.
        /// </summary>
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> Outbox()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await LoadAccountAsync(companyId.Value);

            var campaigns = await _db.SmsCampaigns
                .Where(c => c.CompanyId == companyId)
                .OrderByDescending(c => c.CreatedAtUtc)
                .Take(200)
                .ToListAsync();

            return View(campaigns);
        }

        [HttpGet]
        public IActionResult Send() => RedirectToAction("Index", "SelectedSms");

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> Resend(int campaignId, List<long>? messageIds, CancellationToken cancellationToken)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var selectedIds = (messageIds ?? new List<long>()).Distinct().Take(1000).ToList();
            var campaign = await _db.SmsCampaigns.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == campaignId && c.CompanyId == companyId, cancellationToken);
            if (campaign == null) return NotFound();
            if (selectedIds.Count == 0)
            {
                TempData["StatusMessage"] = "Select at least one failed recipient to resend.";
                return RedirectToAction(nameof(Campaign), new { id = campaignId, failedOnly = true });
            }

            var failedMessages = await _db.SmsMessages.AsNoTracking()
                .Where(m => m.SmsCampaignId == campaignId && m.CompanyId == companyId
                    && selectedIds.Contains(m.Id)
                    && (m.Status == SmsDeliveryStatus.Rejected || m.Status == SmsDeliveryStatus.Failed))
                .ToListAsync(cancellationToken);
            if (failedMessages.Count != selectedIds.Count)
            {
                TempData["StatusMessage"] = "Only failed or rejected messages from this campaign can be resent. Refresh the failed list and try again.";
                return RedirectToAction(nameof(Campaign), new { id = campaignId, failedOnly = true });
            }

            var messages = failedMessages.Select(m => new CustomMessage(
                m.Mobile, m.MessageBody ?? campaign.Message, (int)Math.Min(m.Id, int.MaxValue))).ToList();
            var actor = await _userManager.GetUserAsync(User);
            var resendName = $"Resend: {campaign.Name ?? $"Campaign #{campaign.Id}"}";
            if (resendName.Length > 200) resendName = resendName[..200];
            var result = await _smsService.SendCustomAsync(
                companyId.Value, actor?.Id, messages,
                resendName,
                cancellationToken);

            TempData["StatusMessage"] = result.Success
                ? $"Resend created as campaign #{result.Campaign!.Id}: {result.AcceptedCount} accepted, {result.RejectedCount} rejected."
                : $"Resend did not complete: {result.Error ?? "The gateway accepted no messages."}";
            return RedirectToAction(nameof(Campaign), new { id = campaignId, failedOnly = true });
        }

        /// <summary>Searches recent recipient outcomes for this company only.</summary>
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> Logs(DateTime? from, DateTime? to, string? status, string? search, int page = 1, CancellationToken cancellationToken = default)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var today = DateTime.UtcNow.Date;
            var start = (from ?? today.AddDays(-30)).Date;
            var end = (to ?? today).Date;
            if (end < start) (start, end) = (end, start);
            end = end.AddDays(1); // inclusive end date in the date filter
            search = string.IsNullOrWhiteSpace(search) ? null : search.Trim()[..Math.Min(search.Trim().Length, 100)];

            var query = _db.SmsMessages.AsNoTracking()
                .Include(m => m.Campaign)
                .Where(m => m.CompanyId == companyId && m.CreatedAtUtc >= start && m.CreatedAtUtc < end);

            if (Enum.TryParse<SmsDeliveryStatus>(status, true, out var parsedStatus) && Enum.IsDefined(parsedStatus))
                query = query.Where(m => m.Status == parsedStatus);
            else
                status = null;

            if (search != null)
                query = query.Where(m => m.Mobile.Contains(search)
                    || (m.GatewayMessageId != null && m.GatewayMessageId.Contains(search))
                    || (m.ResponseDescription != null && m.ResponseDescription.Contains(search))
                    || (m.Campaign.Name != null && m.Campaign.Name.Contains(search)));

            const int pageSize = 50;
            var total = await query.CountAsync(cancellationToken);
            var pageCount = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
            page = Math.Clamp(page, 1, pageCount);
            var messages = await query.OrderByDescending(m => m.CreatedAtUtc)
                .ThenByDescending(m => m.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            // Whole-request failures may have no recipient rows, so show them separately.
            var failedCampaigns = await _db.SmsCampaigns.AsNoTracking()
                .Where(c => c.CompanyId == companyId && c.CreatedAtUtc >= start && c.CreatedAtUtc < end
                    && c.Status == SmsCampaignStatus.Failed && !c.Messages.Any())
                .OrderByDescending(c => c.CreatedAtUtc)
                .Take(20)
                .ToListAsync(cancellationToken);

            await LoadAccountAsync(companyId.Value);
            return View(new SmsLogsViewModel
            {
                From = start,
                To = end.AddDays(-1),
                Status = status,
                Search = search,
                Page = page,
                PageSize = pageSize,
                TotalRows = total,
                Messages = messages,
                FailedCampaigns = failedCampaigns
            });
        }

        /// <summary>
        /// Polls Advanta for delivery reports on a campaign's messages.
        ///
        /// The webhook is the primary mechanism, so this exists to fill gaps -
        /// a missed callback, a period when the platform was down, or simply
        /// impatience. It costs one API call per message, which is why it is
        /// a deliberate button rather than something that runs on page load.
        ///
        /// Only messages still awaiting a final status are polled. Re-checking
        /// something already Delivered or Failed would spend calls confirming
        /// what is already known.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> CheckDelivery(int id, CancellationToken cancellationToken)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var campaign = await _db.SmsCampaigns
                .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId, cancellationToken);

            if (campaign == null) return NotFound();

            var account = await _db.SmsAccounts
                .FirstOrDefaultAsync(a => a.CompanyId == companyId, cancellationToken);

            if (account == null ||
                string.IsNullOrWhiteSpace(account.AdvantaApiKey) ||
                string.IsNullOrWhiteSpace(account.AdvantaPartnerId))
            {
                TempData["StatusMessage"] = "This company's Advanta credentials are not configured.";
                return RedirectToAction(nameof(Campaign), new { id });
            }

            var pending = await _db.SmsMessages
                .Where(m => m.SmsCampaignId == id
                         && m.GatewayMessageId != null
                         && m.Status == SmsDeliveryStatus.Sent)
                .Take(100) // capped: one API call each, so a huge campaign is polled in batches
                .ToListAsync(cancellationToken);

            if (pending.Count == 0)
            {
                TempData["StatusMessage"] = "Every message in this campaign already has a final status.";
                return RedirectToAction(nameof(Campaign), new { id });
            }

            var credentials = SmsGatewayAccountCredentials.Create(account, _customSettingsProtector);

            var updated = 0;
            var stillWaiting = 0;

            foreach (var msg in pending)
            {
                var report = await _gateway.GetDeliveryReportAsync(
                    credentials, msg.GatewayMessageId!, cancellationToken);

                if (!report.Success)
                {
                    // "No dlr" is the normal case for a recent send - the
                    // network has not reported yet. Counted rather than
                    // treated as an error.
                    stillWaiting++;
                    continue;
                }

                msg.ResponseDescription = report.Description;

                var mapped = DeliveryStatusMapper.Map(report.Description);

                if (mapped == null)
                {
                    stillWaiting++;
                    continue;
                }

                msg.Status = mapped.Value;

                if (mapped == SmsDeliveryStatus.Delivered)
                {
                    msg.DeliveredAtUtc = report.DeliveredAtUtc ?? DateTime.UtcNow;
                }

                if (report.NetworkId != null)
                {
                    msg.NetworkId = report.NetworkId;
                }

                updated++;
            }

            await _db.SaveChangesAsync(cancellationToken);

            TempData["StatusMessage"] = stillWaiting > 0
                ? $"Updated {updated} message(s). {stillWaiting} have no report yet - Safaricom can take 18-24 hours to report an absent subscriber."
                : $"Updated {updated} message(s).";

            return RedirectToAction(nameof(Campaign), new { id });
        }

        /// <summary>
        /// Detail view for one campaign, including per-recipient outcomes.
        /// </summary>
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> Campaign(int id, bool failedOnly = false)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            await LoadAccountAsync(companyId.Value);

            // The CompanyId check here is the tenant-isolation guard: without
            // it, changing the id in the URL would expose another company's
            // campaign and its recipient list.
            var campaign = await _db.SmsCampaigns
                .Include(c => c.Messages)
                .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId);

            if (campaign == null) return NotFound();

            ViewBag.FailedOnly = failedOnly;

            return View(campaign);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services.Sms;
using BomaFiti.Services;

namespace BomaFiti.Areas.SuperAdmin.Controllers;

[Area("SuperAdmin")]
[Authorize(Policy = "AreaAccess:console:communications")]
public sealed class CommunicationsController(
    BomaPlatformDbContext db,
    UserManager<ApplicationUser> userManager,
    ISmsSendService sms) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var model = new PlatformCommunicationViewModel();
        await PopulateCompaniesAsync(model, ct);
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send(PlatformCommunicationViewModel model, CancellationToken ct)
    {
        model.SelectedCompanyIds ??= new List<int>();
        await PopulateCompaniesAsync(model, ct);
        var companyIds = model.Companies.Select(c => c.Id).ToHashSet();
        model.SelectedCompanyIds = model.SelectedCompanyIds
            .Where(companyIds.Contains).Distinct().ToList();
        model.RecipientType = NormalizeRecipientType(model.RecipientType);

        if (model.SelectedCompanyIds.Count == 0)
            ModelState.AddModelError(nameof(model.SelectedCompanyIds), "Select at least one landlord company.");
        if (!ModelState.IsValid) return View("Index", model);

        var targets = model.SelectedCompanyIds.Count == 0
            ? new List<ApplicationUser>()
            : await db.Users
                .Where(u => u.CompanyId.HasValue && model.SelectedCompanyIds.Contains(u.CompanyId.Value)
                    && u.TenantId == null)
                .ToListAsync(ct);
        var recipients = new Dictionary<string, CustomMessage>(StringComparer.Ordinal);
        var skipped = 0;
        var rowNumber = 0;
        foreach (var target in targets)
        {
            var isOwner = await userManager.IsInRoleAsync(target, AppRoles.Owner);
            var isCompanyStaff = !isOwner && await userManager.IsInRoleAsync(target, AppRoles.Staff);
            if (model.RecipientType == "Landlords" && !isOwner) continue;
            if (model.RecipientType == "Staff" && !isCompanyStaff) continue;
            if (model.RecipientType == "All" && !isOwner && !isCompanyStaff) continue;
            if (target.LockoutEnd > DateTimeOffset.UtcNow) continue;
            if (string.IsNullOrWhiteSpace(target.PhoneNumber)) { skipped++; continue; }
            var phone = PhoneNumberNormalizer.Normalize(target.PhoneNumber);
            if (!phone.IsValid) { skipped++; continue; }

            var companyName = target.CompanyId.HasValue
                ? model.Companies.FirstOrDefault(c => c.Id == target.CompanyId.Value)?.Name ?? string.Empty
                : string.Empty;
            var personalized = model.Message
                .Replace("{{name}}", target.FullName, StringComparison.OrdinalIgnoreCase)
                .Replace("{{company}}", companyName, StringComparison.OrdinalIgnoreCase);
            recipients.TryAdd(phone.Normalized!, new CustomMessage(phone.Normalized!, personalized, ++rowNumber));
        }

        if (recipients.Count == 0)
        {
            ModelState.AddModelError(string.Empty, "No selected recipients have a usable phone number.");
            return View("Index", model);
        }

        var platformCompany = await db.Companies.FirstOrDefaultAsync(
            c => c.Slug == BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug, ct);
        if (platformCompany == null)
        {
            ModelState.AddModelError(string.Empty, "The platform SMS account is not initialized yet.");
            return View("Index", model);
        }

        var actor = await userManager.GetUserAsync(User);
        var result = await sms.SendCustomAsync(
            platformCompany.Id,
            actor?.Id,
            recipients.Values.ToList(),
            string.IsNullOrWhiteSpace(model.CampaignName) ? "Platform communication" : model.CampaignName.Trim(),
            ct);

        if (!result.Success)
        {
            ModelState.AddModelError(string.Empty, result.Error ?? "The message could not be sent.");
            return View("Index", model);
        }

        TempData["StatusMessage"] = $"Sent to {result.AcceptedCount} selected recipient(s). " +
            $"{result.UnitsCharged:N0} units used." + (skipped > 0 ? $" {skipped} recipients were skipped because their phone number is missing or invalid." : string.Empty);
        return RedirectToAction(nameof(Campaign), new { id = result.Campaign!.Id });
    }

    [HttpGet]
    public async Task<IActionResult> Logs(DateTime? from, DateTime? to, string? status, string? search, int page = 1, CancellationToken ct = default)
    {
        var companyId = await GetPlatformCompanyIdAsync(ct);
        if (companyId == null) return NotFound();
        var today = DateTime.UtcNow.Date;
        var start = (from ?? today.AddDays(-30)).Date;
        var end = (to ?? today).Date;
        if (end < start) (start, end) = (end, start);
        end = end.AddDays(1);
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim()[..Math.Min(search.Trim().Length, 100)];

        var query = db.SmsMessages.AsNoTracking().Include(m => m.Campaign)
            .Where(m => m.CompanyId == companyId && m.CreatedAtUtc >= start && m.CreatedAtUtc < end);
        if (Enum.TryParse<SmsDeliveryStatus>(status, true, out var parsed) && Enum.IsDefined(parsed))
            query = query.Where(m => m.Status == parsed);
        else status = null;
        if (search != null)
            query = query.Where(m => m.Mobile.Contains(search)
                || (m.GatewayMessageId != null && m.GatewayMessageId.Contains(search))
                || (m.ResponseDescription != null && m.ResponseDescription.Contains(search))
                || (m.Campaign.Name != null && m.Campaign.Name.Contains(search)));

        const int pageSize = 50;
        var total = await query.CountAsync(ct);
        var pageCount = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        page = Math.Clamp(page, 1, pageCount);
        var rows = await query.OrderByDescending(m => m.CreatedAtUtc).ThenByDescending(m => m.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return View(new SmsLogsViewModel
        {
            From = start, To = end.AddDays(-1), Status = status, Search = search,
            Page = page, PageSize = pageSize, TotalRows = total, Messages = rows
        });
    }

    [HttpGet]
    public async Task<IActionResult> Campaign(int id, bool failedOnly = false, CancellationToken ct = default)
    {
        var companyId = await GetPlatformCompanyIdAsync(ct);
        if (companyId == null) return NotFound();
        var campaign = await db.SmsCampaigns.AsNoTracking().Include(c => c.Messages)
            .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId, ct);
        if (campaign == null) return NotFound();
        ViewBag.FailedOnly = failedOnly;
        return View(campaign);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Resend(int campaignId, List<long>? messageIds, CancellationToken ct)
    {
        var companyId = await GetPlatformCompanyIdAsync(ct);
        if (companyId == null) return NotFound();
        var campaign = await db.SmsCampaigns.AsNoTracking().FirstOrDefaultAsync(c => c.Id == campaignId && c.CompanyId == companyId, ct);
        if (campaign == null) return NotFound();
        var selectedIds = (messageIds ?? new()).Distinct().Take(1000).ToList();
        var failures = await db.SmsMessages.AsNoTracking().Where(m => m.CompanyId == companyId
            && m.SmsCampaignId == campaignId && selectedIds.Contains(m.Id)
            && (m.Status == SmsDeliveryStatus.Failed || m.Status == SmsDeliveryStatus.Rejected)).ToListAsync(ct);
        if (selectedIds.Count == 0 || failures.Count != selectedIds.Count)
        {
            TempData["StatusMessage"] = "Choose failed or rejected messages from this campaign to resend.";
            return RedirectToAction(nameof(Campaign), new { id = campaignId, failedOnly = true });
        }

        var messages = failures.Select(m => new CustomMessage(m.Mobile, m.MessageBody ?? campaign.Message, (int)Math.Min(m.Id, int.MaxValue))).ToList();
        var actor = await userManager.GetUserAsync(User);
        var resendName = $"Resend: {campaign.Name ?? $"Campaign #{campaign.Id}"}";
        if (resendName.Length > 200) resendName = resendName[..200];
        var result = await sms.SendCustomAsync(companyId.Value, actor?.Id, messages, resendName, ct);
        TempData["StatusMessage"] = result.Success
            ? $"Resend campaign #{result.Campaign!.Id}: {result.AcceptedCount} accepted, {result.RejectedCount} rejected."
            : $"Resend failed: {result.Error ?? "The gateway accepted no messages."}";
        return RedirectToAction(nameof(Campaign), new { id = campaignId, failedOnly = true });
    }

    private Task<int?> GetPlatformCompanyIdAsync(CancellationToken ct) => db.Companies.AsNoTracking()
        .Where(c => c.Slug == BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug)
        .Select(c => (int?)c.Id).FirstOrDefaultAsync(ct);

    private async Task PopulateCompaniesAsync(PlatformCommunicationViewModel model, CancellationToken ct)
    {
        var options = await db.Companies.AsNoTracking()
            .Where(c => c.Slug != BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug)
            .OrderBy(c => c.Name)
            .Select(c => new PlatformCommunicationCompanyOption { Id = c.Id, Name = c.Name })
            .ToListAsync(ct);

        var users = await db.Users.AsNoTracking()
            .Where(u => u.CompanyId.HasValue && options.Select(c => c.Id).Contains(u.CompanyId.Value) && u.TenantId == null)
            .ToListAsync(ct);
        foreach (var option in options)
        {
            var companyUsers = users.Where(u => u.CompanyId == option.Id).ToList();
            foreach (var companyUser in companyUsers)
            {
                if (await userManager.IsInRoleAsync(companyUser, AppRoles.Owner)) option.OwnerCount++;
                else option.StaffCount++;

                if (!PhoneNumberNormalizer.Normalize(companyUser.PhoneNumber).IsValid)
                    option.MissingPhoneCount++;
            }
        }
        var platformStaff = await userManager.GetUsersInRoleAsync(AppRoles.PlatformAdmin);
        model.Companies = options;
    }

    private static string NormalizeRecipientType(string? value) => value is "Staff" or "All" ? value : "Landlords";
}

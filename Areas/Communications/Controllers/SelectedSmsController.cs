using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Sms;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Trustline.Boma.Data;
using Trustline.Boma.Models;

namespace BomaFiti.Areas.Communications.Controllers;

[Area("Communications")]
[Authorize(Policy = "ModuleAccess:boma")]
[Authorize(Policy = "AreaAccess:boma:communications")]
public sealed class SelectedSmsController(
    BomaPlatformDbContext platformDb,
    BomaDbContext bomaDb,
    ICurrentCompanyContext companyContext,
    UserManager<ApplicationUser> userManager,
    ISmsSendService smsService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string recipientType = "Tenants", string tenantStatus = "Active", int? propertyId = null,
        string? search = null, bool hasArrears = false, CancellationToken ct = default)
    {
        var companyId = await companyContext.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();

        var model = new SelectedSmsViewModel
        {
            RecipientType = NormalizeType(recipientType),
            TenantStatus = NormalizeStatus(tenantStatus),
            PropertyId = propertyId,
            Search = string.IsNullOrWhiteSpace(search) ? null : search.Trim()[..Math.Min(search.Trim().Length, 100)],
            HasArrears = hasArrears
        };
        await PopulateAsync(model, companyId.Value, ct);
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send(SelectedSmsViewModel model, CancellationToken ct)
    {
        var companyId = await companyContext.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        model.RecipientType = NormalizeType(model.RecipientType);
        model.TenantStatus = NormalizeStatus(model.TenantStatus);
        model.SelectedRecipientKeys = (model.SelectedRecipientKeys ?? new()).Distinct().Take(500).ToList();
        if (model.SelectedRecipientKeys.Count == 0)
            ModelState.AddModelError(nameof(model.SelectedRecipientKeys), "Select at least one recipient.");
        if (!ModelState.IsValid)
        {
            await PopulateAsync(model, companyId.Value, ct);
            return View("Index", model);
        }

        // Always resolve posted keys from this company's live records. The browser never supplies a phone number or balance to send against.
        var visible = await GetRecipientsAsync(model, companyId.Value, ct);
        var selected = visible.Where(r => model.SelectedRecipientKeys.Contains(r.Key)).ToList();
        if (selected.Count != model.SelectedRecipientKeys.Count)
        {
            ModelState.AddModelError(string.Empty, "Some selected recipients are no longer available. Refresh the list and try again.");
            await PopulateAsync(model, companyId.Value, ct);
            return View("Index", model);
        }

        var messages = selected.Select(r => new CustomMessage(
            r.Mobile,
            RenderMessage(model.Message, r),
            r.Id)).ToList();
        var currentUser = await userManager.GetUserAsync(User);
        var result = await smsService.SendCustomAsync(companyId.Value, currentUser?.Id, messages, model.CampaignName, ct);
        if (!result.Success)
        {
            ModelState.AddModelError(string.Empty, result.Error ?? "The message could not be sent.");
            await PopulateAsync(model, companyId.Value, ct);
            return View("Index", model);
        }
        TempData["StatusMessage"] = $"Sent to {result.AcceptedCount} recipient(s). {result.RejectedCount} rejected. {result.UnitsCharged:N0} SMS units used.";
        return RedirectToAction("Campaign", "Sms", new { area = "Communications", id = result.Campaign!.Id });
    }

    private async Task PopulateAsync(SelectedSmsViewModel model, int companyId, CancellationToken ct)
    {
        var account = await platformDb.SmsAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.CompanyId == companyId, ct);
        model.SenderId = account?.SenderId;
        model.CurrentBalance = account?.AdvantaReportedBalance ?? 0m;
        model.Properties = await bomaDb.Properties.AsNoTracking().Where(p => p.CompanyId == companyId && p.IsActive)
            .OrderBy(p => p.Name).Select(p => new SelectedSmsProperty { Id = p.Id, Name = p.Name }).ToListAsync(ct);
        model.Recipients = await GetRecipientsAsync(model, companyId, ct);
    }

    private async Task<List<SelectedSmsRecipient>> GetRecipientsAsync(SelectedSmsViewModel model, int companyId, CancellationToken ct)
    {
        var results = new List<SelectedSmsRecipient>();
        if (model.RecipientType is "Tenants" or "All")
        {
            var tenants = bomaDb.Tenants.AsNoTracking().Where(t => t.CompanyId == companyId);
            if (model.Search is { Length: > 0 } term)
                tenants = tenants.Where(t => t.Name.Contains(term) || (t.Phone != null && t.Phone.Contains(term)));
            if (model.TenantStatus == "Active") tenants = tenants.Where(t => bomaDb.Leases.Any(l => l.TenantId == t.Id && l.IsActive));
            if (model.TenantStatus == "Former") tenants = tenants.Where(t => !bomaDb.Leases.Any(l => l.TenantId == t.Id && l.IsActive));
            if (model.PropertyId.HasValue) tenants = tenants.Where(t => bomaDb.Leases.Any(l => l.TenantId == t.Id && l.IsActive && l.Unit.PropertyId == model.PropertyId.Value));

            var tenantRows = await tenants.OrderBy(t => t.Name).Take(500).Select(t => new
            {
                t.Id, t.Name, t.Phone,
                House = bomaDb.Leases.Where(l => l.TenantId == t.Id && l.IsActive)
                    .OrderByDescending(l => l.StartDate).Select(l => l.Unit.UnitNumber).FirstOrDefault(),
                Balance = bomaDb.Invoices.Where(i => i.CompanyId == companyId && i.Lease.TenantId == t.Id
                        && i.Status != InvoiceStatus.Void && (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid))
                    .Sum(i => (decimal?)(i.TotalAmount - i.AmountPaid)) ?? 0m,
                Active = bomaDb.Leases.Any(l => l.TenantId == t.Id && l.IsActive)
            }).ToListAsync(ct);

            results.AddRange(tenantRows.Where(t => !model.HasArrears || t.Balance > 0).Select(t => new SelectedSmsRecipient
            {
                Id = t.Id, Key = $"tenant:{t.Id}", Name = t.Name, Mobile = t.Phone ?? string.Empty,
                HouseNumber = t.House, Balance = t.Balance, Status = t.Active ? "Active" : "Former"
            }));
        }

        if (model.RecipientType is "Staff" or "All")
        {
            var staffQuery = platformDb.Users.AsNoTracking().Where(u => u.CompanyId == companyId
                && platformDb.UserRoles.Any(ur => ur.UserId == u.Id
                    && platformDb.Roles.Any(role => role.Id == ur.RoleId && role.Name == AppRoles.Staff)));
            if (model.Search is { Length: > 0 } staffTerm)
                staffQuery = staffQuery.Where(u => u.FullName.Contains(staffTerm)
                    || (u.PhoneNumber != null && u.PhoneNumber.Contains(staffTerm)));
            var staff = await staffQuery.OrderBy(u => u.FullName).Take(500).ToListAsync(ct);
            results.AddRange(staff.Select(u => new SelectedSmsRecipient
                {
                    Id = 0, Key = $"staff:{u.Id}", Name = u.FullName, Mobile = u.PhoneNumber ?? string.Empty, Status = "Staff"
                }));
        }
        return results;
    }

    private static string RenderMessage(string template, SelectedSmsRecipient recipient) => template
        .Replace("{{name}}", recipient.Name, StringComparison.OrdinalIgnoreCase)
        .Replace("{{houseNumber}}", recipient.HouseNumber ?? "", StringComparison.OrdinalIgnoreCase)
        .Replace("{{balance}}", recipient.Key.StartsWith("staff:", StringComparison.Ordinal)
            ? string.Empty
            : recipient.Balance.ToString("N2", System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);

    private static string NormalizeType(string? value) => value is "Staff" or "All" ? value : "Tenants";
    private static string NormalizeStatus(string? value) => value is "Former" or "All" ? value : "Active";
}

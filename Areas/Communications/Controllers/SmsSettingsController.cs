using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;

namespace BomaFiti.Areas.Communications.Controllers;

[Area("Communications")]
[Authorize(Policy = "ModuleAccess:boma")]
[Authorize(Policy = "AreaAccess:boma:billing-settings")]
public sealed class SmsSettingsController(BomaPlatformDbContext db, ICurrentCompanyContext companyContext) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var companyId = await companyContext.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        var account = await db.SmsAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.CompanyId == companyId, ct);
        return View(new SmsProviderSettingsViewModel
        {
            SenderId = account?.SenderId,
            PartnerId = account?.AdvantaPartnerId,
            HasApiKey = !string.IsNullOrWhiteSpace(account?.AdvantaApiKey),
            IsActive = account?.IsActive ?? true
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(SmsProviderSettingsViewModel model, CancellationToken ct)
    {
        var companyId = await companyContext.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        if (!ModelState.IsValid) return View(model);
        var account = await db.SmsAccounts.FirstOrDefaultAsync(a => a.CompanyId == companyId, ct);
        if (account == null)
        {
            account = new SmsAccount { CompanyId = companyId.Value, SellRatePerUnit = 0.80m };
            db.SmsAccounts.Add(account);
        }
        account.SenderId = Clean(model.SenderId, 20);
        account.AdvantaPartnerId = Clean(model.PartnerId, 100);
        if (!string.IsNullOrWhiteSpace(model.ApiKey)) account.AdvantaApiKey = model.ApiKey.Trim();
        if (model.ClearApiKey) account.AdvantaApiKey = null;
        account.IsActive = model.IsActive;
        await db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = "SMS provider settings saved for this company. Refresh the gateway balance before sending.";
        return RedirectToAction(nameof(Index));
    }

    private static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        return value[..Math.Min(value.Length, max)];
    }
}

public sealed class SmsProviderSettingsViewModel
{
    [MaxLength(20)] public string? SenderId { get; set; }
    [MaxLength(100)] public string? PartnerId { get; set; }
    [MaxLength(500), DataType(DataType.Password)] public string? ApiKey { get; set; }
    public bool HasApiKey { get; set; }
    public bool ClearApiKey { get; set; }
    public bool IsActive { get; set; } = true;
}

using System;
using System.Linq;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.Communications.Controllers;

[Area("Communications")]
[Authorize(Policy = "ModuleAccess:boma")]
[Authorize(Policy = "AreaAccess:boma:billing-settings")]
[Authorize(Roles = AppRoles.Owner + "," + AppRoles.SuperAdmin)]
public sealed class SmsSettingsController(
    BomaPlatformDbContext db,
    ICurrentCompanyContext companyContext,
    ISmsBalanceService balanceService,
    CustomSmsGatewaySettingsProtector protector) : Controller
{
    private const string Advanta = "Advanta";
    private const string Custom = "Custom";

    [HttpGet]
    public async Task<IActionResult> Index(bool platform, CancellationToken ct)
    {
        var companyId = await ResolveCompanyIdAsync(platform, ct);
        if (companyId == null) return Forbid();
        // CompanyId scopes the lookup. Settings are never copied from the
        // platform account or another landlord; identical provider credentials
        // may be saved independently on multiple company rows.
        var account = await db.SmsAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.CompanyId == companyId, ct);
        return View(ToViewModel(account, platform));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(SmsProviderSettingsViewModel model, CancellationToken ct)
    {
        var companyId = await ResolveCompanyIdAsync(model.IsPlatformAccount, ct);
        if (companyId == null) return Forbid();
        var account = await db.SmsAccounts.FirstOrDefaultAsync(a => a.CompanyId == companyId, ct);
        var currentCustom = protector.Unprotect(account?.CustomSmsGatewaySettingsProtected);
        model.HasApiKey = !string.IsNullOrWhiteSpace(account?.AdvantaApiKey);
        var apiKeyWasSubmitted = !string.IsNullOrWhiteSpace(model.ApiKey);
        model.HasCustomAuthenticationValue = !string.IsNullOrWhiteSpace(currentCustom?.AuthenticationValue);
        model.CompanyId = companyId;
        model.SmsAccountId = account?.Id;
        if (model.Provider == Advanta)
        {
            // The custom header inputs are hidden for Advanta. Ignore their
            // binding errors so blank optional rows cannot block this save.
            foreach (var key in ModelState.Keys
                         .Where(key => key.StartsWith("Headers[", StringComparison.Ordinal))
                         .ToList())
            {
                ModelState.Remove(key);
            }
        }
        var normalizedPartnerId = model.PartnerId?.Trim();
        if (model.Provider == Advanta && account != null &&
            !string.Equals(
                normalizedPartnerId,
                account.AdvantaPartnerId,
                StringComparison.OrdinalIgnoreCase) &&
            !apiKeyWasSubmitted)
        {
            ModelState.AddModelError(nameof(model.ApiKey),
                "The Partner ID changed. Enter the API key issued for this Partner ID; the previously saved key is not reused for a different account.");
        }
        if (!ModelState.IsValid || !ValidateProviderSettings(model, currentCustom))
        {
            if (account != null)
            {
                model.ReportedBalance = account.AdvantaReportedBalance;
                model.BalanceCheckedAtUtc = account.AdvantaBalanceCheckedAtUtc;
            }
            return View(model);
        }

        account ??= new SmsAccount { CompanyId = companyId.Value, SellRatePerUnit = 0.80m };
        if (db.Entry(account).State == EntityState.Detached) db.SmsAccounts.Add(account);
        account.SmsProvider = model.Provider;
        account.AdvantaBaseUrl = model.BaseUrl.Trim().TrimEnd('/');
        account.SenderId = Clean(model.SenderId, 20);
        account.IsActive = model.IsActive;

        if (model.Provider == Advanta)
        {
            // A provider change must not leave another gateway's credentials on this account.
            account.CustomSmsGatewaySettingsProtected = null;
            account.AdvantaPartnerId = Clean(normalizedPartnerId, 100);
            if (!string.IsNullOrWhiteSpace(model.ApiKey))
                account.AdvantaApiKey = model.ApiKey.Trim();
        }
        else
        {
            account.AdvantaPartnerId = null;
            account.AdvantaApiKey = null;
            var settings = new CustomSmsGatewaySettings
            {
                BaseUrl = account.AdvantaBaseUrl,
                SendEndpoint = model.SendEndpoint.Trim(),
                SendMethod = model.SendMethod.Trim().ToUpperInvariant(),
                BalanceEndpoint = model.BalanceEndpoint.Trim(),
                BalanceMethod = model.BalanceMethod.Trim().ToUpperInvariant(),
                AuthenticationType = model.AuthenticationType,
                AuthenticationHeaderName = string.IsNullOrWhiteSpace(model.AuthenticationHeaderName)
                    ? "X-Api-Key" : model.AuthenticationHeaderName.Trim(),
                AuthenticationValue = model.ClearAuthenticationValue
                    ? null
                    : string.IsNullOrWhiteSpace(model.AuthenticationValue)
                        ? currentCustom?.AuthenticationValue
                        : model.AuthenticationValue.Trim(),
                SendParametersJson = model.SendParametersJson,
                BalanceParametersJson = model.BalanceParametersJson,
                SendRequestBodyJson = model.SendRequestBodyJson,
                BalanceRequestBodyJson = model.BalanceRequestBodyJson,
                SendSuccessJsonPath = Clean(model.SendSuccessJsonPath, 200),
                SendSuccessValue = Clean(model.SendSuccessValue, 100),
                BalanceValueJsonPath = model.BalanceValueJsonPath.Trim(),
                MessageIdJsonPath = Clean(model.MessageIdJsonPath, 200),
                Footer = Clean(model.Footer, 500)
            };
            settings.Headers = model.Headers.Take(8).Select((header, index) => new CustomSmsHeader
            {
                Name = Clean(header.Name, 100) ?? string.Empty,
                Value = header.ClearSavedValue
                    ? string.Empty
                    : !string.IsNullOrWhiteSpace(header.Value)
                        ? header.Value.Trim()
                        : currentCustom?.Headers.ElementAtOrDefault(index)?.Value ?? string.Empty,
                IncludeInBalance = header.IncludeInBalance
            }).ToList();
            account.CustomSmsGatewaySettingsProtected = protector.Protect(settings);

            var customConfigurationChanged = !string.Equals(
                JsonSerializer.Serialize(currentCustom), JsonSerializer.Serialize(settings), StringComparison.Ordinal);
            if (customConfigurationChanged)
            {
                account.AdvantaReportedBalance = null;
                account.AdvantaBalanceCheckedAtUtc = null;
            }
        }

        // Do not display a balance fetched before the company saved this
        // configuration. Only a successful connection test can repopulate it.
        account.AdvantaReportedBalance = null;
        account.AdvantaBalanceCheckedAtUtc = null;

        await db.SaveChangesAsync(ct);
        var connection = await balanceService.RefreshTenantBalanceAsync(companyId.Value, ct);
        var credentialChange = model.Provider == Advanta
            ? apiKeyWasSubmitted
                ? "The new company API key was saved and tested."
                : model.HasApiKey
                    ? "No new API key was submitted, so the company's existing key was retained and tested."
                    : "No API key was submitted."
            : "The custom provider settings were saved and tested.";

        if (connection.Success)
        {
            TempData["StatusMessage"] = $"SMS provider settings saved. {credentialChange} Connection succeeded. Provider balance: {connection.Balance?.ToString("N2") ?? "not reported"}.";
        }
        else
        {
            var accountForMessage = await db.SmsAccounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.CompanyId == companyId, ct);
            var customForMessage = accountForMessage?.SmsProvider == Custom
                ? protector.Unprotect(accountForMessage.CustomSmsGatewaySettingsProtected)
                : null;
            var requestBaseUrl = accountForMessage?.SmsProvider == Custom
                ? customForMessage?.BaseUrl
                : accountForMessage?.AdvantaBaseUrl;
            var host = Uri.TryCreate(requestBaseUrl, UriKind.Absolute, out var requestUri)
                ? requestUri.Host
                : "not configured";
            TempData["ErrorMessage"] = $"SMS provider settings saved. {credentialChange} Connection failed: {connection.Error ?? "The provider returned no details."} Request host: {host}.";
        }
        return RedirectToAction(nameof(Index), new { platform = model.IsPlatformAccount });
    }

    private async Task<int?> ResolveCompanyIdAsync(bool platform, CancellationToken ct)
    {
        if (!platform) return await companyContext.GetEffectiveCompanyIdAsync();
        if (!User.IsInRole(AppRoles.SuperAdmin)) return null;
        return await db.Companies.AsNoTracking()
            .Where(c => c.Slug == BomaFiti.Data.Seed.DbSeeder.BomaPlatformCompanySlug)
            .Select(c => (int?)c.Id)
            .FirstOrDefaultAsync(ct);
    }

    private SmsProviderSettingsViewModel ToViewModel(SmsAccount? account, bool platformAccount)
    {
        var custom = protector.Unprotect(account?.CustomSmsGatewaySettingsProtected);
        var headers = custom?.Headers.Select(h => new CustomSmsHeaderViewModel
        {
            Name = h.Name,
            HasSavedValue = !string.IsNullOrWhiteSpace(h.Value),
            IncludeInBalance = h.IncludeInBalance
        }).ToList() ?? new();
        while (headers.Count < 4) headers.Add(new CustomSmsHeaderViewModel());

        return new SmsProviderSettingsViewModel
        {
            CompanyId = account?.CompanyId,
            SmsAccountId = account?.Id,
            IsPlatformAccount = platformAccount,
            Provider = account?.SmsProvider == Custom ? Custom : Advanta,
            BaseUrl = account?.AdvantaBaseUrl ?? custom?.BaseUrl ?? string.Empty,
            SenderId = account?.SenderId,
            PartnerId = account?.AdvantaPartnerId,
            HasApiKey = !string.IsNullOrWhiteSpace(account?.AdvantaApiKey),
            IsActive = account?.IsActive ?? true,
            ReportedBalance = account?.AdvantaReportedBalance,
            BalanceCheckedAtUtc = account?.AdvantaBalanceCheckedAtUtc,
            SendEndpoint = custom?.SendEndpoint ?? "/messages/bulk",
            SendMethod = custom?.SendMethod ?? "POST",
            BalanceEndpoint = custom?.BalanceEndpoint ?? "/balance",
            BalanceMethod = custom?.BalanceMethod ?? "POST",
            AuthenticationType = custom?.AuthenticationType ?? "None",
            AuthenticationHeaderName = custom?.AuthenticationHeaderName ?? "Authorization",
            HasCustomAuthenticationValue = !string.IsNullOrWhiteSpace(custom?.AuthenticationValue),
            Headers = headers,
            SendParametersJson = custom?.SendParametersJson ?? "{}",
            BalanceParametersJson = custom?.BalanceParametersJson ?? "{}",
            SendRequestBodyJson = custom?.SendRequestBodyJson ?? "{\"to\":{{recipient}},\"message\":{{message}},\"from\":{{senderId}}}",
            BalanceRequestBodyJson = custom?.BalanceRequestBodyJson ?? "{}",
            SendSuccessJsonPath = custom?.SendSuccessJsonPath,
            SendSuccessValue = custom?.SendSuccessValue ?? "true",
            BalanceValueJsonPath = custom?.BalanceValueJsonPath ?? "credit",
            MessageIdJsonPath = custom?.MessageIdJsonPath,
            Footer = custom?.Footer
        };
    }

    private bool ValidateProviderSettings(SmsProviderSettingsViewModel model, CustomSmsGatewaySettings? currentCustom)
    {
        if (model.Provider is not (Advanta or Custom))
        {
            ModelState.AddModelError(nameof(model.Provider), "Choose Advanta or Custom HTTP/JSON provider.");
            return false;
        }
        if (!Uri.TryCreate(model.BaseUrl, UriKind.Absolute, out var baseUri) ||
            baseUri.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(baseUri.Host) ||
            !string.IsNullOrEmpty(baseUri.UserInfo))
        {
            ModelState.AddModelError(nameof(model.BaseUrl), model.Provider == Advanta
                ? "Enter the Advanta API base URL issued for this account."
                : "Enter a complete HTTPS gateway URL.");
            return false;
        }
        if (model.Provider == Advanta)
        {
            var validAdvanta = true;
            if (string.IsNullOrWhiteSpace(model.SenderId))
            {
                ModelState.AddModelError(nameof(model.SenderId), "Enter this company's approved sender ID.");
                validAdvanta = false;
            }
            var partnerId = model.PartnerId?.Trim();
            if (string.IsNullOrWhiteSpace(partnerId))
            {
                ModelState.AddModelError(nameof(model.PartnerId), "Enter this company's Advanta Partner ID.");
                validAdvanta = false;
            }
            else if (partnerId.Length > 100)
            {
                ModelState.AddModelError(nameof(model.PartnerId), "The Partner ID is too long.");
                validAdvanta = false;
            }
            if (string.IsNullOrWhiteSpace(model.ApiKey) && !model.HasApiKey)
            {
                ModelState.AddModelError(nameof(model.ApiKey), "Enter this company's Advanta API key.");
                validAdvanta = false;
            }
            return validAdvanta;
        }

        var valid = true;
        if (string.IsNullOrWhiteSpace(model.SendEndpoint) || string.IsNullOrWhiteSpace(model.BalanceEndpoint))
        {
            ModelState.AddModelError(string.Empty, "Custom provider send and balance endpoints are required.");
            valid = false;
        }
        if (!AllowedMethod(model.SendMethod) || !AllowedMethod(model.BalanceMethod))
        {
            ModelState.AddModelError(string.Empty, "Custom provider methods must be GET, POST, PUT, or PATCH.");
            valid = false;
        }
        if (!ValidJsonObject(model.SendParametersJson) || !ValidJsonObject(model.BalanceParametersJson))
        {
            ModelState.AddModelError(string.Empty, "Request parameters must be valid JSON objects.");
            valid = false;
        }
        if (model.SendMethod != "GET" && !ValidJsonTemplate(model.SendRequestBodyJson))
        {
            ModelState.AddModelError(nameof(model.SendRequestBodyJson), "Send request body must be a valid JSON object.");
            valid = false;
        }
        if (model.BalanceMethod != "GET" && !ValidJsonObject(model.BalanceRequestBodyJson))
        {
            ModelState.AddModelError(nameof(model.BalanceRequestBodyJson), "Balance request body must be a valid JSON object.");
            valid = false;
        }
        if (string.IsNullOrWhiteSpace(model.BalanceValueJsonPath))
        {
            ModelState.AddModelError(nameof(model.BalanceValueJsonPath), "Enter the JSON path to the numeric balance field.");
            valid = false;
        }
        if (model.AuthenticationType != "None" &&
            string.IsNullOrWhiteSpace(model.AuthenticationValue) &&
            string.IsNullOrWhiteSpace(currentCustom?.AuthenticationValue) &&
            !model.ClearAuthenticationValue)
        {
            ModelState.AddModelError(nameof(model.AuthenticationValue), "Enter an authentication value for this custom provider.");
            valid = false;
        }
        return valid;
    }

    private static bool AllowedMethod(string? method) =>
        method is "GET" or "POST" or "PUT" or "PATCH";

    private static bool ValidJsonTemplate(string? json)
    {
        var sample = (string.IsNullOrWhiteSpace(json) ? "{}" : json)
            .Replace("{{message}}", "\"sample message\"", StringComparison.Ordinal)
            .Replace("{{recipient}}", "\"254700000000\"", StringComparison.Ordinal)
            .Replace("{{recipients}}", "[\"254700000000\"]", StringComparison.Ordinal)
            .Replace("{{messages}}", "[{\"recipient\":\"254700000000\",\"message\":\"sample\"}]", StringComparison.Ordinal)
            .Replace("{{senderId}}", "\"SENDER\"", StringComparison.Ordinal)
            .Replace("{{footer}}", "\"footer\"", StringComparison.Ordinal)
            .Replace("{{scheduledFor}}", "\"2026-01-01T00:00:00Z\"", StringComparison.Ordinal)
            .Replace("{{apiKey}}", "\"redacted\"", StringComparison.Ordinal);
        return ValidJsonObject(sample);
    }
    private static bool ValidJsonObject(string? json)
    {
        try { using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json); return document.RootElement.ValueKind == JsonValueKind.Object; }
        catch (JsonException) { return false; }
    }

    private static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        return value[..Math.Min(value.Length, max)];
    }
}

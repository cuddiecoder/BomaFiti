using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace BomaFiti.Services.Sms;

public sealed class CustomSmsGatewaySettings
{
    public string BaseUrl { get; set; } = string.Empty;
    public string SendEndpoint { get; set; } = string.Empty;
    public string SendMethod { get; set; } = "POST";
    public string BalanceEndpoint { get; set; } = string.Empty;
    public string BalanceMethod { get; set; } = "POST";
    public string AuthenticationType { get; set; } = "None";
    public string AuthenticationHeaderName { get; set; } = "Authorization";
    public string? AuthenticationValue { get; set; }
    public List<CustomSmsHeader> Headers { get; set; } = new();
    public string SendParametersJson { get; set; } = "{}";
    public string BalanceParametersJson { get; set; } = "{}";
    public string SendRequestBodyJson { get; set; } = "{\"to\":{{recipient}},\"message\":{{message}},\"from\":{{senderId}}}";
    public string BalanceRequestBodyJson { get; set; } = "{}";
    public string? SendSuccessJsonPath { get; set; }
    public string? SendSuccessValue { get; set; }
    public string BalanceValueJsonPath { get; set; } = "credit";
    public string? MessageIdJsonPath { get; set; }
    public string? Footer { get; set; }
}

public sealed class CustomSmsHeader
{
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public bool IncludeInBalance { get; set; } = true;
}

public sealed class CustomSmsGatewaySettingsProtector
{
    private readonly IDataProtector _protector;

    public CustomSmsGatewaySettingsProtector(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector("BomaFiti.CompanyCustomSmsGatewaySettings.v1");
    }

    public string Protect(CustomSmsGatewaySettings settings) =>
        _protector.Protect(JsonSerializer.Serialize(settings));

    public CustomSmsGatewaySettings? Unprotect(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        try { return JsonSerializer.Deserialize<CustomSmsGatewaySettings>(_protector.Unprotect(value)); }
        catch (CryptographicException) { return null; }
        catch (JsonException) { return null; }
    }
}
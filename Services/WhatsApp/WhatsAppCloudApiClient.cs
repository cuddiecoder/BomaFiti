using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using BomaFiti.Services.Sms;

namespace BomaFiti.Services.WhatsApp;

public sealed class WhatsAppCloudApiOptions
{
    public string? AccessToken { get; set; }
    public string? PhoneNumberId { get; set; }
    public string GraphApiVersion { get; set; } = "v27.0";
    public string? InvoiceTemplateName { get; set; }
    public string? ReceiptTemplateName { get; set; }
    public string? WaterBillTemplateName { get; set; }
    public string LanguageCode { get; set; } = "en";
}

public sealed record WhatsAppSendResult(bool Accepted, string? MessageId = null, string? Error = null);

public interface IWhatsAppCloudApiClient
{
    bool IsConfigured { get; }
    Task<WhatsAppSendResult> SendTemplateAsync(string? templateName, string language, string? recipient,
        IReadOnlyCollection<string> values, WhatsAppCloudApiOptions? companyOptions = null, CancellationToken ct = default);
}

/// <summary>Meta WhatsApp Cloud API sender for approved positional templates.</summary>
public sealed class WhatsAppCloudApiClient(HttpClient http, IOptions<WhatsAppCloudApiOptions> options,
    ILogger<WhatsAppCloudApiClient> logger) : IWhatsAppCloudApiClient
{
    private readonly WhatsAppCloudApiOptions _options = options.Value;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.AccessToken)
        && !string.IsNullOrWhiteSpace(_options.PhoneNumberId);

    public async Task<WhatsAppSendResult> SendTemplateAsync(string? templateName, string language,
        string? recipient, IReadOnlyCollection<string> values, WhatsAppCloudApiOptions? companyOptions = null,
        CancellationToken ct = default)
    {
        var settings = companyOptions ?? _options;
        if (string.IsNullOrWhiteSpace(settings.AccessToken) || string.IsNullOrWhiteSpace(settings.PhoneNumberId))
            return new(false, Error: "WhatsApp Cloud API is not configured for this company (missing token or phone number ID).");
        if (string.IsNullOrWhiteSpace(templateName)) return new(false, Error: "The required approved WhatsApp template name is not configured.");
        var phone = PhoneNumberNormalizer.Normalize(recipient);
        if (!phone.IsValid) return new(false, Error: phone.Error ?? "Tenant phone number is invalid.");

        var version = settings.GraphApiVersion.Trim().Trim('/');
        if (!version.StartsWith('v')) version = "v" + version;
        var url = $"https://graph.facebook.com/{Uri.EscapeDataString(version)}/{Uri.EscapeDataString(settings.PhoneNumberId!)}/messages";
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.AccessToken);
        request.Content = JsonContent.Create(new
        {
            messaging_product = "whatsapp",
            recipient_type = "individual",
            to = phone.Normalized,
            type = "template",
            template = new
            {
                name = templateName,
                language = new { code = string.IsNullOrWhiteSpace(language) ? "en" : language },
                components = values.Count == 0 ? Array.Empty<object>() : new object[]
                {
                    new { type = "body", parameters = values.Select(value => new { type = "text", text = value }).ToArray() }
                }
            }
        });

        try
        {
            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("WhatsApp Cloud API rejected a template send with HTTP {StatusCode}.", (int)response.StatusCode);
                return new(false, Error: $"Meta rejected the WhatsApp message (HTTP {(int)response.StatusCode}). Check the template, recipient opt-in, and API permissions.");
            }

            using var json = JsonDocument.Parse(body);
            var id = json.RootElement.TryGetProperty("messages", out var messages) && messages.GetArrayLength() > 0
                && messages[0].TryGetProperty("id", out var messageId) ? messageId.GetString() : null;
            return new(true, id);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "WhatsApp Cloud API request failed.");
            return new(false, Error: "WhatsApp Cloud API request failed. Check server connectivity and Meta configuration.");
        }
    }
}

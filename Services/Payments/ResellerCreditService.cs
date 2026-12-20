using System;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Services.Sms;

namespace BomaFiti.Services.Payments
{
    public record ResellerCreditResult(
        bool Success, string? Error, decimal? PreviousBalance, decimal? NewBalance, int? SmsUnits);

    public interface IResellerCreditService
    {
        Task<ResellerCreditResult> CreditAsync(
            string childUsername, decimal amountKes, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Wraps Advanta's Reseller Credit API - the same mechanism as manual
    /// crediting through Advanta's own portal, called programmatically.
    ///
    /// Uses Trustline's OWN reseller credentials from PlatformSettings, never
    /// a tenant's. This is the reseller account crediting a child account -
    /// the tenant has no credentials capable of doing this themselves.
    /// </summary>
    public class ResellerCreditService : IResellerCreditService
    {
        private readonly HttpClient _http;
        private readonly IPlatformSettingsService _platformSettings;
        private readonly ILogger<ResellerCreditService> _logger;

        public ResellerCreditService(
            HttpClient http, IPlatformSettingsService platformSettings, ILogger<ResellerCreditService> logger)
        {
            _http = http;
            _platformSettings = platformSettings;
            _logger = logger;
        }

        public async Task<ResellerCreditResult> CreditAsync(
            string childUsername, decimal amountKes, CancellationToken cancellationToken = default)
        {
            // GetResellerCredentialsAsync returns null rather than empty
            // strings when Boma Fiti's own reseller account is not yet
            // configured - a call that cannot possibly succeed should say so
            // plainly rather than reaching Advanta and getting back an opaque
            // "invalid credentials" error.
            var credentials = await _platformSettings.GetResellerCredentialsAsync(cancellationToken);

            if (credentials == null)
            {
                _logger.LogError(
                    "Cannot credit {Child}: Boma Fiti's reseller credentials are not configured.",
                    childUsername);
                return new ResellerCreditResult(
                    false, "Boma Fiti's reseller account is not configured yet.", null, null, null);
            }

            // The base URL is a separate field on the same settings row - not
            // part of AdvantaCredentials, which carries only what the gateway
            // needs to authenticate the caller.
            var settings = await _platformSettings.GetAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(settings.AdvantaBaseUrl))
            {
                return new ResellerCreditResult(false, "The Advanta API base URL has not been configured.", null, null, null);
            }
            var baseUrl = settings.AdvantaBaseUrl.Trim().TrimEnd('/');

            var payload = new
            {
                apikey = credentials.ApiKey,
                partnerID = credentials.PartnerId,
                // The client's Advanta USERNAME, not their numeric partner
                // ID - using the numeric ID here returns response code 1005,
                // "the child account is invalid", which reads like a
                // permissions problem rather than a wrong field.
                childID = childUsername,
                amount = ((int)Math.Ceiling(amountKes)).ToString()
            };

            HttpResponseMessage response;

            try
            {
                response = await _http.PostAsJsonAsync(
                    $"{baseUrl}/api/services/credit", payload, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Reseller credit request failed for {Child}.", childUsername);
                return new ResellerCreditResult(false, "Could not reach the SMS gateway.", null, null, null);
            }

            var body = await response.Content.ReadFromJsonAsync<AdvantaCreditResponse>(cancellationToken: cancellationToken);

            if (body?.ResponseCode == 200)
            {
                decimal.TryParse(body.PrevBalance, out var prev);
                decimal.TryParse(body.NewBalance, out var next);
                int.TryParse(body.SmsUnits, out var units);

                _logger.LogInformation(
                    "Credited {Child} with {Amount} KES ({Units} units). Balance {Prev} -> {New}.",
                    childUsername, amountKes, units, prev, next);

                return new ResellerCreditResult(true, null, prev, next, units);
            }

            _logger.LogError(
                "Reseller credit REJECTED for {Child}: code {Code}, {Desc}",
                childUsername, body?.ResponseCode, body?.ResponseDescription);

            return new ResellerCreditResult(false, body?.ResponseDescription ?? "Unknown error", null, null, null);
        }

        private class AdvantaCreditResponse
        {
            [JsonPropertyName("response-code")]
            public int ResponseCode { get; set; }

            [JsonPropertyName("response-description")]
            public string? ResponseDescription { get; set; }

            [JsonPropertyName("prev-balance")]
            public string? PrevBalance { get; set; }

            [JsonPropertyName("sms-units")]
            public string? SmsUnits { get; set; }

            [JsonPropertyName("new-balance")]
            public string? NewBalance { get; set; }
        }
    }
}

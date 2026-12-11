using Microsoft.Extensions.Options;
using System;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BomaFiti.Services.Payments
{
    public class MpesaSettings
    {
        public string Environment { get; set; } = "sandbox";
        public string ConsumerKey { get; set; } = string.Empty;
        public string ConsumerSecret { get; set; } = string.Empty;
        public string ShortCode { get; set; } = string.Empty;
        public string Passkey { get; set; } = string.Empty;
        public string CallbackBaseUrl { get; set; } = string.Empty;
        public string CallbackSecret { get; set; } = string.Empty;

        public string BaseUrl => Environment == "production"
            ? "https://api.safaricom.co.ke"
            : "https://sandbox.safaricom.co.ke";
    }

    public record StkPushResult(bool Success, string? MerchantRequestId, string? CheckoutRequestId, string? Error);

    public interface IMpesaService
    {
        Task<StkPushResult> InitiateStkPushAsync(
            string phoneNumber, decimal amount, string accountReference, string description,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Wraps Safaricom's Daraja STK Push API.
    ///
    /// Requires a publicly reachable HTTPS callback URL - Safaricom will not
    /// call back to localhost. This entire feature is untestable until the
    /// application is deployed, same as the Advanta delivery-report webhook.
    /// </summary>
    public class MpesaService : IMpesaService
    {
        private readonly HttpClient _http;
        private readonly MpesaSettings _settings;
        private readonly ILogger<MpesaService> _logger;

        private string? _cachedToken;
        private DateTime _tokenExpiresAtUtc;

        public MpesaService(HttpClient http, IOptions<MpesaSettings> settings, ILogger<MpesaService> logger)
        {
            _http = http;
            _settings = settings.Value;
            _logger = logger;
        }

        private async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
        {
            // Tokens last an hour on Daraja. Cached with a safety margin
            // rather than fetched per request, since every STK push
            // otherwise costs an extra round trip for no reason.
            if (_cachedToken != null && DateTime.UtcNow < _tokenExpiresAtUtc)
            {
                return _cachedToken;
            }

            var credentials = Convert.ToBase64String(
                Encoding.UTF8.GetBytes($"{_settings.ConsumerKey}:{_settings.ConsumerSecret}"));

            var request = new HttpRequestMessage(HttpMethod.Get,
                $"{_settings.BaseUrl}/oauth/v1/generate?grant_type=client_credentials");
            request.Headers.Add("Authorization", $"Basic {credentials}");

            var response = await _http.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Failed to obtain Daraja access token: {Status}", response.StatusCode);
                return null;
            }

            var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
            _cachedToken = body.GetProperty("access_token").GetString();
            _tokenExpiresAtUtc = DateTime.UtcNow.AddMinutes(55);

            return _cachedToken;
        }

        public async Task<StkPushResult> InitiateStkPushAsync(
            string phoneNumber, decimal amount, string accountReference, string description,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(_settings.CallbackSecret) || _settings.CallbackSecret.Length < 32 ||
                string.IsNullOrWhiteSpace(_settings.CallbackBaseUrl))
            {
                return new StkPushResult(false, null, null,
                    "M-Pesa callback security is not configured.");
            }

            var token = await GetAccessTokenAsync(cancellationToken);
            if (token == null)
            {
                return new StkPushResult(false, null, null, "Could not authenticate with M-Pesa.");
            }

            var timestamp = DateTime.Now.ToString("yyyyMMddHHmmss");
            var password = Convert.ToBase64String(
                Encoding.UTF8.GetBytes($"{_settings.ShortCode}{_settings.Passkey}{timestamp}"));

            var payload = new
            {
                BusinessShortCode = _settings.ShortCode,
                Password = password,
                Timestamp = timestamp,
                TransactionType = "CustomerPayBillOnline",
                Amount = (int)Math.Ceiling(amount), // M-Pesa takes whole shillings
                PartyA = phoneNumber,
                PartyB = _settings.ShortCode,
                PhoneNumber = phoneNumber,
                CallBackURL = $"{_settings.CallbackBaseUrl.TrimEnd('/')}/api/mpesa/{Uri.EscapeDataString(_settings.CallbackSecret)}/callback",
                AccountReference = accountReference,
                TransactionDesc = description
            };

            var request = new HttpRequestMessage(HttpMethod.Post,
                $"{_settings.BaseUrl}/mpesa/stkpush/v1/processrequest");
            request.Headers.Add("Authorization", $"Bearer {token}");
            request.Content = JsonContent.Create(payload);

            HttpResponseMessage response;

            try
            {
                response = await _http.SendAsync(request, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "STK push request to Daraja failed.");
                return new StkPushResult(false, null, null, "Could not reach M-Pesa. Try again shortly.");
            }

            var responseBody = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);

            if (!response.IsSuccessStatusCode ||
                !responseBody.TryGetProperty("ResponseCode", out var codeEl) ||
                codeEl.GetString() != "0")
            {
                var desc = responseBody.TryGetProperty("errorMessage", out var errEl)
                    ? errEl.GetString()
                    : "The request was rejected by M-Pesa.";
                return new StkPushResult(false, null, null, desc);
            }

            var merchantRequestId = responseBody.GetProperty("MerchantRequestID").GetString();
            var checkoutRequestId = responseBody.GetProperty("CheckoutRequestID").GetString();

            return new StkPushResult(true, merchantRequestId, checkoutRequestId, null);
        }
    }
}

using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BomaFiti.Services.Sms
{
    /// <summary>
    /// HTTP implementation of <see cref="IAdvantaSmsClient"/>.
    ///
    /// PARSING NOTES - Advanta returns two DIFFERENT response shapes across
    /// all of its endpoints:
    ///
    ///   Success (send):  { "responses": [ { "response-code": 200, ... } ] }
    ///   Failure (any):   { "response-code": 1006, "response-description": "Invalid credentials" }
    ///
    /// Code that assumes the "responses" array always exists will throw on
    /// exactly the cases most worth handling (bad credentials, malformed
    /// request), so both shapes are handled explicitly throughout.
    ///
    /// Type quirks worth knowing, all handled below:
    ///   - "mobile" arrives as a JSON NUMBER in send responses, not a string.
    ///   - "credit" arrives as a STRING ("545.00") in balance responses.
    ///   - "sms-units", "prev-balance" and "new-balance" are also strings.
    /// Reading any of these with the wrong accessor throws.
    /// </summary>
    public class AdvantaSmsClient : IAdvantaSmsClient
    {
        private readonly HttpClient _httpClient;
        private readonly AdvantaSettings _settings;
        private readonly ILogger<AdvantaSmsClient> _logger;

        private const int SuccessResponseCode = 200;

        public AdvantaSmsClient(
            HttpClient httpClient,
            IOptions<AdvantaSettings> settings,
            ILogger<AdvantaSmsClient> logger)
        {
            _httpClient = httpClient;
            _settings = settings.Value;
            _logger = logger;
        }

        // =====================================================================
        // SEND
        // =====================================================================

        public async Task<AdvantaSendResult> SendAsync(
            AdvantaCredentials credentials,
            string senderId,
            IReadOnlyList<string> mobiles,
            string message,
            DateTime? scheduledFor = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(senderId))
            {
                return SendFail("No sender ID configured for this company.");
            }

            if (mobiles == null || mobiles.Count == 0)
            {
                return SendFail("No recipients supplied.");
            }

            if (mobiles.Count > _settings.MaxRecipientsPerRequest)
            {
                // Refuses rather than truncating: silently dropping recipients
                // would mean billing for a send that partially did not happen.
                return SendFail(
                    $"{mobiles.Count} recipients exceeds the per-request limit of " +
                    $"{_settings.MaxRecipientsPerRequest}. Split into smaller batches.");
            }

            if (string.IsNullOrEmpty(message))
            {
                return SendFail("Message body is empty.");
            }

            if (_settings.UseSandbox)
            {
                _logger.LogWarning(
                    "ADVANTA SANDBOX - no SMS actually sent. Sender: {SenderId} | Recipients: {Count} | Message: {Message}",
                    senderId, mobiles.Count, message);

                var sandboxResults = mobiles
                    .Select(m => new AdvantaRecipientResult(
                        m, true, SuccessResponseCode, "Sandbox - not sent",
                        $"SANDBOX-{Guid.NewGuid():N}", null))
                    .ToList();

                return new AdvantaSendResult(true, sandboxResults, null, "sandbox");
            }

            if (string.IsNullOrWhiteSpace(credentials.ApiKey) || string.IsNullOrWhiteSpace(credentials.PartnerId))
            {
                return SendFail("This company's Advanta credentials are not configured.");
            }

            // POST rather than GET: GET would put the API key and full message
            // body in the URL, where they end up in server and proxy logs.
            var payload = new Dictionary<string, object>
            {
                ["apikey"] = credentials.ApiKey,
                ["partnerID"] = credentials.PartnerId,
                ["message"] = message,
                ["shortcode"] = senderId,
                ["mobile"] = string.Join(",", mobiles) // comma-separated string, not a JSON array
            };

            if (scheduledFor.HasValue)
            {
                payload["timeToSend"] = scheduledFor.Value.ToString("yyyy-MM-dd HH:mm");
            }

            var body = await PostAsync("sendsms", payload, credentials.BaseUrl, cancellationToken);

            if (!body.Success)
            {
                return SendFail(body.Error!, body.Raw);
            }

            return ParseSendResponse(body.Raw!, mobiles, senderId);
        }

        // =====================================================================
        // SEND BULK (personalised, one message per recipient)
        // =====================================================================

        public async Task<AdvantaSendResult> SendBulkAsync(
            AdvantaCredentials credentials,
            string senderId,
            IReadOnlyList<AdvantaBulkMessage> messages,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(senderId))
            {
                return SendFail("No sender ID configured for this company.");
            }

            if (messages == null || messages.Count == 0)
            {
                return SendFail("No messages to send.");
            }

            if (messages.Count > _settings.MaxRecipientsPerRequest)
            {
                return SendFail(
                    $"{messages.Count} messages exceeds the per-request limit of " +
                    $"{_settings.MaxRecipientsPerRequest}. Split into smaller batches.");
            }

            if (_settings.UseSandbox)
            {
                _logger.LogWarning(
                    "ADVANTA SANDBOX - no SMS actually sent. Sender: {SenderId} | Messages: {Count}",
                    senderId, messages.Count);

                var sandboxResults = messages
                    .Select(m => new AdvantaRecipientResult(
                        m.Mobile, true, SuccessResponseCode, "Sandbox - not sent",
                        $"SANDBOX-{Guid.NewGuid():N}", null))
                    .ToList();

                return new AdvantaSendResult(true, sandboxResults, null, "sandbox");
            }

            if (string.IsNullOrWhiteSpace(credentials.ApiKey) || string.IsNullOrWhiteSpace(credentials.PartnerId))
            {
                return SendFail("This company's Advanta credentials are not configured.");
            }

            // Credentials and shortcode are repeated on EVERY entry because
            // that is what the endpoint expects - the docs note that any
            // mismatch silently falls back to the first entry's values, so
            // they are written identically rather than relying on that.
            var smslist = messages.Select(m => new Dictionary<string, object>
            {
                ["partnerID"] = credentials.PartnerId,
                ["apikey"] = credentials.ApiKey,
                ["pass_type"] = "plain",
                ["clientsmsid"] = m.ClientSmsId,
                ["mobile"] = m.Mobile,
                ["message"] = m.Message,
                ["shortcode"] = senderId
            }).ToList();

            var payload = new Dictionary<string, object>
            {
                ["count"] = messages.Count,
                ["smslist"] = smslist
            };

            var body = await PostAsync("sendbulk", payload, credentials.BaseUrl, cancellationToken);

            if (!body.Success)
            {
                return SendFail(body.Error!, body.Raw);
            }

            // The response shape matches the single-send endpoint, so the same
            // parser is reused. The requested-recipient list is passed so that
            // anyone the gateway does not mention is recorded as not accepted
            // rather than silently vanishing.
            return ParseSendResponse(
                body.Raw!,
                messages.Select(m => m.Mobile).ToList(),
                senderId);
        }

        // =====================================================================
        // BALANCE
        // =====================================================================

        public async Task<AdvantaBalanceResult> GetBalanceAsync(
            AdvantaCredentials credentials,
            CancellationToken cancellationToken = default)
        {
            if (_settings.UseSandbox)
            {
                // A fixed, obviously-fake figure. Deliberately not a realistic
                // number, so a sandbox balance is never mistaken for a real one
                // during reconciliation.
                return new AdvantaBalanceResult(true, 9999m, "SANDBOX", null);
            }

            if (string.IsNullOrWhiteSpace(credentials.ApiKey) || string.IsNullOrWhiteSpace(credentials.PartnerId))
            {
                return new AdvantaBalanceResult(false, null, null, "Advanta credentials are not configured.");
            }

            var payload = new Dictionary<string, object>
            {
                ["apikey"] = credentials.ApiKey,
                ["partnerID"] = credentials.PartnerId
            };

            var result = await PostAsync("getbalance", payload, credentials.BaseUrl, cancellationToken);

            if (!result.Success)
            {
                return new AdvantaBalanceResult(false, null, null, result.Error);
            }

            try
            {
                using var doc = JsonDocument.Parse(result.Raw!);
                var root = doc.RootElement;

                var code = root.TryGetProperty("response-code", out var c) ? c.GetInt32() : -1;

                if (code != SuccessResponseCode)
                {
                    var desc = root.TryGetProperty("response-description", out var d)
                        ? d.GetString()
                        : "Unknown error.";
                    return new AdvantaBalanceResult(false, null, null, $"Gateway error {code}: {desc}");
                }

                // "credit" is documented as a STRING ("545.00"), so it is read
                // as one and parsed with InvariantCulture - parsing with the
                // server's locale would misread the decimal point in cultures
                // that use a comma.
                decimal? credit = null;
                if (root.TryGetProperty("credit", out var cr))
                {
                    var raw = cr.ValueKind == JsonValueKind.String ? cr.GetString() : cr.GetRawText();
                    if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
                    {
                        credit = parsed;
                    }
                }

                var partnerId = root.TryGetProperty("partner-id", out var p)
                    ? (p.ValueKind == JsonValueKind.String ? p.GetString() : p.GetRawText())
                    : null;

                return new AdvantaBalanceResult(true, credit, partnerId, null);
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Could not parse Advanta balance response. Body: {Body}", result.Raw);
                return new AdvantaBalanceResult(false, null, null, "The gateway returned an unreadable response.");
            }
        }

        // =====================================================================
        // DELIVERY REPORTS
        // =====================================================================

        public async Task<AdvantaDeliveryReport> GetDeliveryReportAsync(
            AdvantaCredentials credentials,
            string messageId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(messageId))
            {
                return new AdvantaDeliveryReport(false, null, null, null, null, null,
                    "No gateway message ID recorded for this message.");
            }

            if (_settings.UseSandbox)
            {
                return new AdvantaDeliveryReport(true, messageId, "DeliveredToTerminal",
                    32, null, DateTime.UtcNow, null);
            }

            if (string.IsNullOrWhiteSpace(credentials.ApiKey) || string.IsNullOrWhiteSpace(credentials.PartnerId))
            {
                return new AdvantaDeliveryReport(false, messageId, null, null, null, null,
                    "Advanta credentials are not configured.");
            }

            var payload = new Dictionary<string, object>
            {
                ["apikey"] = credentials.ApiKey,
                ["partnerID"] = credentials.PartnerId,
                ["messageID"] = messageId
            };

            var result = await PostAsync("getdlr", payload, credentials.BaseUrl, cancellationToken);

            if (!result.Success)
            {
                return new AdvantaDeliveryReport(false, messageId, null, null, null, null, result.Error);
            }

            try
            {
                using var doc = JsonDocument.Parse(result.Raw!);
                var root = doc.RootElement;

                var code = root.TryGetProperty("response-code", out var c) ? c.GetInt32() : -1;

                if (code != SuccessResponseCode)
                {
                    var desc = root.TryGetProperty("response-description", out var d)
                        ? d.GetString()
                        : "Unknown error.";

                    // Response code 1009 means "No dlr" - the network has not
                    // reported yet. That is a normal waiting state, not a
                    // failure, so it is returned as such rather than logged
                    // as an error.
                    return new AdvantaDeliveryReport(false, messageId, null, null, null, null,
                        code == 1009 ? "No delivery report available yet." : $"Gateway error {code}: {desc}");
                }

                var description = root.TryGetProperty("delivery-description", out var dd)
                    ? dd.GetString()
                    : null;

                int? statusCode = root.TryGetProperty("delivery-status", out var ds)
                    && ds.ValueKind == JsonValueKind.Number
                        ? ds.GetInt32()
                        : null;

                int? networkId = root.TryGetProperty("delivery-networkid", out var nid)
                    && nid.ValueKind == JsonValueKind.Number
                        ? nid.GetInt32()
                        : null;

                DateTime? deliveredAt = null;
                if (root.TryGetProperty("delivery-time", out var dt) && dt.ValueKind == JsonValueKind.String)
                {
                    if (DateTime.TryParse(dt.GetString(), out var parsed))
                    {
                        // Advanta reports local time; stored as UTC to match
                        // every other timestamp in the system.
                        deliveredAt = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
                    }
                }

                return new AdvantaDeliveryReport(true, messageId, description, statusCode, networkId, deliveredAt, null);
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Could not parse delivery report for {MessageId}. Body: {Body}",
                    messageId, result.Raw);
                return new AdvantaDeliveryReport(false, messageId, null, null, null, null,
                    "The gateway returned an unreadable response.");
            }
        }
        // =====================================================================
        // RESELLER CREDIT
        // =====================================================================

        public async Task<AdvantaCreditResult> CreditChildAsync(
            AdvantaCredentials resellerCredentials,
            string childId,
            decimal amountKes,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(childId))
            {
                return new AdvantaCreditResult(false, null, null, null, null,
                    "No Advanta child ID set for this company.");
            }

            if (amountKes <= 0)
            {
                return new AdvantaCreditResult(false, null, null, null, null,
                    "Credit amount must be greater than zero.");
            }

            if (_settings.UseSandbox)
            {
                _logger.LogWarning(
                    "ADVANTA SANDBOX - no credit actually transferred. Child: {ChildId} | Amount: {Amount} KES",
                    childId, amountKes);
                return new AdvantaCreditResult(true, 0m, amountKes, amountKes, "Sandbox - not credited", null);
            }

            if (string.IsNullOrWhiteSpace(resellerCredentials.ApiKey) ||
                string.IsNullOrWhiteSpace(resellerCredentials.PartnerId))
            {
                return new AdvantaCreditResult(false, null, null, null, null,
                    "Boma Fiti's reseller credentials are not configured.");
            }

            // NOTE: "amount" is in KENYAN SHILLINGS, not units. Advanta
            // converts using the SMS rate configured for this child on their
            // platform. That rate is a separate setting from Boma Fiti's own
            // SellRatePerUnit, and if the two disagree the units a tenant
            // receives will not match what our ledger says they bought.
            var payload = new Dictionary<string, object>
            {
                ["apikey"] = resellerCredentials.ApiKey,
                ["partnerID"] = resellerCredentials.PartnerId,
                ["childID"] = childId,
                ["amount"] = amountKes.ToString("0.##", CultureInfo.InvariantCulture)
            };

            var result = await PostAsync("credit", payload, resellerCredentials.BaseUrl, cancellationToken);

            if (!result.Success)
            {
                return new AdvantaCreditResult(false, null, null, null, null, result.Error);
            }

            try
            {
                using var doc = JsonDocument.Parse(result.Raw!);
                var root = doc.RootElement;

                var code = root.TryGetProperty("response-code", out var c) ? c.GetInt32() : -1;
                var desc = root.TryGetProperty("response-description", out var d) ? d.GetString() : null;

                if (code != SuccessResponseCode)
                {
                    _logger.LogError(
                        "Advanta refused to credit child {ChildId}. Code {Code}: {Desc}",
                        childId, code, desc);
                    return new AdvantaCreditResult(false, null, null, null, desc,
                        $"Gateway error {code}: {desc}");
                }

                return new AdvantaCreditResult(
                    true,
                    ReadDecimalString(root, "prev-balance"),
                    ReadDecimalString(root, "sms-units"),
                    ReadDecimalString(root, "new-balance"),
                    desc,
                    null);
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Could not parse Advanta credit response. Body: {Body}", result.Raw);
                return new AdvantaCreditResult(false, null, null, null, null,
                    "The gateway returned an unreadable response.");
            }
        }

        // =====================================================================
        // SHARED HELPERS
        // =====================================================================

        /// <summary>
        /// Performs the POST and returns the raw body, converting transport
        /// failures into a plain error string. Keeping this in one place means
        /// timeout and network handling is identical across all endpoints.
        /// </summary>
        private async Task<(bool Success, string? Raw, string? Error)> PostAsync(
            string endpoint, Dictionary<string, object> payload, string? baseUrl,
            CancellationToken cancellationToken)
        {
            // Company-specific gateway URLs override the platform default. This
            // keeps existing accounts working when they have credentials but no
            // per-company URL configured yet.
            var effectiveBaseUrl = string.IsNullOrWhiteSpace(baseUrl)
                ? _settings.BaseUrl
                : baseUrl;

            if (!Uri.TryCreate(effectiveBaseUrl, UriKind.Absolute, out var baseUri) ||
                (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            {
                return (false, null,
                    "The Advanta base URL is missing or invalid. Set a gateway URL for this company or configure the platform default.");
            }

            var url = new Uri(baseUri.ToString().TrimEnd('/') + $"/api/services/{endpoint}");

            try
            {
                var json = JsonSerializer.Serialize(payload);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await _httpClient.PostAsync(url, content, cancellationToken);
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError(
                        "Advanta {Endpoint} returned HTTP {Status}. Body: {Body}",
                        endpoint, response.StatusCode, body);
                    return (false, body, $"Gateway returned HTTP {(int)response.StatusCode}.");
                }

                return (true, body, null);
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Distinguished from caller-initiated cancellation so the
                // reported reason is accurate.
                _logger.LogError("Advanta {Endpoint} timed out.", endpoint);
                return (false, null, "The gateway did not respond in time.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Advanta {Endpoint} request failed.", endpoint);
                return (false, null, $"Could not reach the SMS gateway: {ex.Message}");
            }
        }

        /// <summary>
        /// Reads a numeric field that Advanta returns as a string. Tolerates
        /// it arriving as a real number too, since the docs are not fully
        /// consistent across endpoints.
        /// </summary>
        private static decimal? ReadDecimalString(JsonElement root, string property)
        {
            if (!root.TryGetProperty(property, out var el)) return null;

            var raw = el.ValueKind == JsonValueKind.String ? el.GetString() : el.GetRawText();

            return decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null;
        }

        private AdvantaSendResult ParseSendResponse(string body, IReadOnlyList<string> requested, string senderId)
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;

                // Flat error object - no "responses" array.
                if (!root.TryGetProperty("responses", out var responses))
                {
                    var code = root.TryGetProperty("response-code", out var c) ? c.GetInt32() : -1;
                    var desc = root.TryGetProperty("response-description", out var d)
                        ? d.GetString()
                        : "Unknown gateway error.";

                    _logger.LogError(
                        "Advanta rejected the whole request for sender {SenderId}. Code {Code}: {Desc}",
                        senderId, code, desc);

                    return SendFail($"Gateway error {code}: {desc}", body);
                }

                var results = new List<AdvantaRecipientResult>();

                foreach (var item in responses.EnumerateArray())
                {
                    var code = item.TryGetProperty("response-code", out var rc) ? rc.GetInt32() : -1;
                    var desc = item.TryGetProperty("response-description", out var rd) ? rd.GetString() : null;

                    // "mobile" is a JSON number here, so GetString() would throw.
                    string mobile = string.Empty;
                    if (item.TryGetProperty("mobile", out var m))
                    {
                        mobile = m.ValueKind == JsonValueKind.Number
                            ? m.GetInt64().ToString()
                            : m.GetString() ?? string.Empty;
                    }

                    string? messageId = null;
                    if (item.TryGetProperty("messageid", out var mid))
                    {
                        messageId = mid.ValueKind == JsonValueKind.Number
                            ? mid.GetInt64().ToString()
                            : mid.GetString();
                    }

                    int? networkId = item.TryGetProperty("networkid", out var nid)
                        && nid.ValueKind == JsonValueKind.Number
                            ? nid.GetInt32()
                            : null;

                    results.Add(new AdvantaRecipientResult(
                        mobile, code == SuccessResponseCode, code, desc, messageId, networkId));
                }

                // Any requested recipient the gateway did not mention is
                // recorded as NOT accepted. Without this, a short response
                // would leave those recipients simply missing and the caller
                // could not tell whether they succeeded - the safe assumption
                // is that they did not, so they are never billed.
                var reported = results.Select(r => r.Mobile).ToHashSet();
                foreach (var requestedMobile in requested)
                {
                    if (!reported.Contains(requestedMobile))
                    {
                        results.Add(new AdvantaRecipientResult(
                            requestedMobile, false, -1, "Not reported by the gateway.", null, null));
                    }
                }

                return new AdvantaSendResult(true, results, null, body);
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex,
                    "Could not parse Advanta send response for sender {SenderId}. Body: {Body}",
                    senderId, body);
                return SendFail("The gateway returned a response that could not be understood.", body);
            }
        }

        private static AdvantaSendResult SendFail(string reason, string? raw = null) =>
            new(false, Array.Empty<AdvantaRecipientResult>(), reason, raw);
    }
}

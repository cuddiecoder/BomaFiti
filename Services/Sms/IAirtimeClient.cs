using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BomaFiti.Services.Sms
{
    /// <summary>
    /// One tenant's airtime credentials.
    ///
    /// Deliberately a separate type from AdvantaCredentials: airtime uses
    /// App-Key and App-Token sent as HTTP headers, whereas SMS uses apikey and
    /// partnerID in the request body. They are issued separately and are not
    /// interchangeable, so keeping them as distinct types means one can never
    /// be passed where the other is expected.
    /// </summary>
    public record AirtimeCredentials(string AppKey, string AppToken);

    /// <summary>One recipient of an airtime disbursement.</summary>
    public record AirtimeRequestItem(string Mobile, decimal AmountKes);

    /// <summary>What Advanta reported for one recipient.</summary>
    public record AirtimeResultItem(
        string Mobile,
        decimal AmountKes,
        bool Accepted,
        int ResponseCode,
        string? Message,
        string? RequestId,
        decimal? Discount);

    /// <summary>
    /// The outcome of a disbursement request.
    ///
    /// As with SMS, a successful HTTP request can still contain rejected
    /// recipients - so RequestSucceeded and the per-recipient results answer
    /// different questions, and a caller checking only the former would
    /// report money as sent that never left.
    /// </summary>
    public record AirtimeSendResult(
        bool RequestSucceeded,
        IReadOnlyList<AirtimeResultItem> Results,
        string? FailureReason,
        string? RawResponse)
    {
        public int AcceptedCount => Results.Count(r => r.Accepted);
        public int RejectedCount => Results.Count(r => !r.Accepted);
        public decimal AcceptedAmount => Results.Where(r => r.Accepted).Sum(r => r.AmountKes);
        public decimal TotalDiscount => Results.Where(r => r.Accepted).Sum(r => r.Discount ?? 0m);
    }

    public interface IAirtimeClient
    {
        Task<AirtimeSendResult> SendAsync(
            AirtimeCredentials credentials,
            IReadOnlyList<AirtimeRequestItem> recipients,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Talks to Advanta's airtime disbursement API.
    ///
    /// LIMITS, per Advanta's documentation - enforced here rather than left to
    /// the gateway, so an out-of-range amount produces a clear message instead
    /// of an opaque rejection after the request has been made:
    ///   - 1 to 1,000 recipients per request
    ///   - KES 10 minimum, KES 10,000 maximum per recipient
    ///
    /// NO BALANCE ENDPOINT EXISTS. Unlike SMS, there is no way to check
    /// available funds beforehand or reconcile afterward. A disbursement that
    /// fails for insufficient funds will only be discoverable from the
    /// response, which is why every response is stored verbatim.
    /// </summary>
    public class AirtimeClient : IAirtimeClient
    {
        private readonly HttpClient _httpClient;
        private readonly AdvantaSettings _settings;
        private readonly ILogger<AirtimeClient> _logger;

        public const decimal MinAmount = 10m;
        public const decimal MaxAmount = 10000m;
        public const int MaxRecipients = 1000;

        /// <summary>Advanta's per-recipient success code: queued for disbursal.</summary>
        private const int QueuedResponseCode = 201;

        public AirtimeClient(
            HttpClient httpClient,
            IOptions<AdvantaSettings> settings,
            ILogger<AirtimeClient> logger)
        {
            _httpClient = httpClient;
            _settings = settings.Value;
            _logger = logger;
        }

        public async Task<AirtimeSendResult> SendAsync(
            AirtimeCredentials credentials,
            IReadOnlyList<AirtimeRequestItem> recipients,
            CancellationToken cancellationToken = default)
        {
            if (recipients == null || recipients.Count == 0)
            {
                return Fail("No recipients supplied.");
            }

            if (recipients.Count > MaxRecipients)
            {
                return Fail($"{recipients.Count} recipients exceeds the limit of {MaxRecipients} per request.");
            }

            // Amount validation happens before the request rather than after,
            // because a rejected disbursement still costs a round trip and
            // gives a less specific error than naming the offending row.
            var invalid = recipients
                .Where(r => r.AmountKes < MinAmount || r.AmountKes > MaxAmount)
                .ToList();

            if (invalid.Any())
            {
                var example = invalid.First();
                return Fail(
                    $"{invalid.Count} recipient(s) have an amount outside the allowed range " +
                    $"of KES {MinAmount:N0}-{MaxAmount:N0}. For example {example.Mobile} at KES {example.AmountKes:N2}.");
            }

            if (_settings.UseSandbox)
            {
                _logger.LogWarning(
                    "AIRTIME SANDBOX - no airtime actually disbursed. Recipients: {Count} | Total: KES {Total}",
                    recipients.Count, recipients.Sum(r => r.AmountKes));

                var sandboxResults = recipients
                    .Select(r => new AirtimeResultItem(
                        r.Mobile, r.AmountKes, true, QueuedResponseCode,
                        "Sandbox - not disbursed", $"SANDBOX-{Guid.NewGuid():N}", 0m))
                    .ToList();

                return new AirtimeSendResult(true, sandboxResults, null, "sandbox");
            }

            if (string.IsNullOrWhiteSpace(credentials.AppKey) || string.IsNullOrWhiteSpace(credentials.AppToken))
            {
                return Fail("This company's airtime credentials are not configured.");
            }

            var payload = new
            {
                recipients = recipients.Select(r => new
                {
                    recipient = r.Mobile,
                    amount = r.AmountKes
                }).ToList()
            };

            var url = $"{_settings.BaseUrl.TrimEnd('/')}/api/v3/airtime/send";

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url);

                // Credentials go in HEADERS for airtime, unlike the SMS
                // endpoints which carry them in the body.
                request.Headers.Add("App-Key", credentials.AppKey);
                request.Headers.Add("App-Token", credentials.AppToken);

                request.Content = new StringContent(
                    JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var response = await _httpClient.SendAsync(request, cancellationToken);
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError(
                        "Airtime API returned HTTP {Status}. Body: {Body}", response.StatusCode, body);
                    return Fail($"Gateway returned HTTP {(int)response.StatusCode}.", body);
                }

                return ParseResponse(body, recipients);
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // A timeout is especially awkward here: the disbursement may
                // well have gone through. The message says so rather than
                // implying nothing happened, because retrying blindly could
                // pay everyone twice.
                _logger.LogError("Airtime request timed out.");
                return Fail(
                    "The gateway did not respond in time. The disbursement may still have been processed - " +
                    "check with Advanta before retrying, to avoid paying twice.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Airtime request failed.");
                return Fail($"Could not reach the airtime gateway: {ex.Message}");
            }
        }

        private AirtimeSendResult ParseResponse(string body, IReadOnlyList<AirtimeRequestItem> requested)
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;

                var code = root.TryGetProperty("code", out var c) ? c.GetInt32() : -1;

                if (!root.TryGetProperty("results", out var results))
                {
                    var message = root.TryGetProperty("message", out var m)
                        ? m.GetString()
                        : "Unknown gateway error.";

                    _logger.LogError("Airtime request rejected. Code {Code}: {Message}", code, message);
                    return Fail($"Gateway error {code}: {message}", body);
                }

                var items = new List<AirtimeResultItem>();

                foreach (var item in results.EnumerateArray())
                {
                    var mobile = ReadString(item, "recipient");
                    var amount = ReadDecimal(item, "amount") ?? 0m;
                    var itemCode = item.TryGetProperty("code", out var ic) && ic.ValueKind == JsonValueKind.Number
                        ? ic.GetInt32()
                        : -1;
                    var message = ReadString(item, "message");
                    var requestId = ReadString(item, "request_id");
                    var discount = ReadDecimal(item, "discount");

                    items.Add(new AirtimeResultItem(
                        mobile ?? string.Empty,
                        amount,
                        itemCode == QueuedResponseCode,
                        itemCode,
                        message,
                        requestId,
                        discount));
                }

                // Any requested recipient the gateway did not mention is
                // recorded as NOT accepted. With money involved, assuming an
                // unreported recipient succeeded would overstate what was
                // actually paid out.
                var reported = items.Select(i => i.Mobile).ToHashSet();
                foreach (var r in requested)
                {
                    if (!reported.Contains(r.Mobile))
                    {
                        items.Add(new AirtimeResultItem(
                            r.Mobile, r.AmountKes, false, -1,
                            "Not reported by the gateway.", null, null));
                    }
                }

                return new AirtimeSendResult(true, items, null, body);
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Could not parse airtime response. Body: {Body}", body);
                return Fail("The gateway returned a response that could not be understood.", body);
            }
        }

        /// <summary>
        /// Reads a field that may arrive as either a string or a number -
        /// request_id appears as a number in the documented sample, but
        /// recipient is a string, and being strict about either would throw.
        /// </summary>
        private static string? ReadString(JsonElement element, string property)
        {
            if (!element.TryGetProperty(property, out var el)) return null;

            return el.ValueKind switch
            {
                JsonValueKind.String => el.GetString(),
                JsonValueKind.Number => el.GetRawText(),
                _ => null
            };
        }

        private static decimal? ReadDecimal(JsonElement element, string property)
        {
            if (!element.TryGetProperty(property, out var el)) return null;

            if (el.ValueKind == JsonValueKind.Number) return el.GetDecimal();

            if (el.ValueKind == JsonValueKind.String &&
                decimal.TryParse(el.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }

            return null;
        }

        private static AirtimeSendResult Fail(string reason, string? raw = null) =>
            new(false, Array.Empty<AirtimeResultItem>(), reason, raw);
    }
}
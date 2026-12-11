using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services.Sms;

namespace BomaFiti.Controllers
{
    /// <summary>
    /// Receives delivery reports pushed by Advanta.
    ///
    /// SECURITY - this endpoint is deliberately unauthenticated, because
    /// Advanta's callback carries no credentials, signature or shared secret.
    /// It simply POSTs a payload to whatever URL is configured. Two things
    /// stand in for authentication:
    ///
    ///   1. A SECRET PATH SEGMENT, stored in PlatformSettings. The URL is not
    ///      guessable, so the endpoint is not discoverable by scanning.
    ///
    ///   2. STRICT MATCHING. A report is only acted on when its messageid
    ///      matches a message this platform actually sent. A forged report has
    ///      nothing to attach itself to, so even a leaked URL cannot corrupt
    ///      delivery data - the worst it achieves is wasted requests.
    ///
    /// Neither alone would be adequate; together they mean the realistic
    /// impact of the URL leaking is nil.
    ///
    /// ALWAYS RETURNS 200. Gateways commonly retry on a non-2xx response, and
    /// a report we cannot match is not a transient failure - retrying it would
    /// never succeed. Returning 200 for everything and logging the mismatch
    /// keeps their queue clean while leaving the problem visible on our side.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [Route("api/dlr")]
    public class DeliveryReportController : ControllerBase
    {
        private readonly BomaPlatformDbContext _db;
        private readonly IPlatformSettingsService _platformSettings;
        private readonly ILogger<DeliveryReportController> _logger;

        public DeliveryReportController(
            BomaPlatformDbContext db,
            IPlatformSettingsService platformSettings,
            ILogger<DeliveryReportController> logger)
        {
            _db = db;
            _platformSettings = platformSettings;
            _logger = logger;
        }

        /// <summary>
        /// Advanta's callback payload. Property names match their JSON exactly
        /// (lowercase "messageid", camelCase "timeTaken") - renaming them here
        /// would silently bind nothing.
        /// </summary>
        public class DlrPayload
        {
            public string? Description { get; set; }
            public string? MessageId { get; set; }
            public string? TimeTaken { get; set; }
            public string? Timestamp { get; set; }
        }

        [HttpPost("{secret}")]
        public async Task<IActionResult> Receive(string secret, [FromBody] DlrPayload payload,
            CancellationToken cancellationToken)
        {
            var settings = await _platformSettings.GetAsync(cancellationToken);

            // Constant-time comparison is unnecessary here - the secret is a
            // path segment already visible in server logs and proxy history,
            // so timing analysis is not the realistic threat. Strict message
            // matching below is what actually protects the data.
            if (string.IsNullOrWhiteSpace(settings.DlrWebhookSecret) ||
                !string.Equals(secret, settings.DlrWebhookSecret, StringComparison.Ordinal))
            {
                _logger.LogWarning("Delivery report received on an invalid webhook path.");
                return NotFound();
            }

            if (payload == null || string.IsNullOrWhiteSpace(payload.MessageId))
            {
                _logger.LogWarning("Delivery report received with no message ID.");
                return Ok();
            }

            var message = await _db.SmsMessages
                .FirstOrDefaultAsync(m => m.GatewayMessageId == payload.MessageId, cancellationToken);

            if (message == null)
            {
                // Either a forged report, or one for a message sent before
                // this platform existed. Logged rather than errored, since
                // there is nothing to retry.
                _logger.LogWarning(
                    "Delivery report for unknown message {MessageId} - ignored.", payload.MessageId);
                return Ok();
            }

            ApplyReport(message, payload.Description, payload.Timestamp);

            await _db.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Delivery report applied: message {MessageId} is now {Status} ({Description}).",
                payload.MessageId, message.Status, payload.Description);

            return Ok();
        }

        /// <summary>
        /// Applies a report to a message.
        ///
        /// The raw description is stored ALWAYS, even when the status cannot
        /// be mapped - so an unrecognised value from Advanta is visible and
        /// diagnosable rather than silently discarded.
        ///
        /// The status itself changes only when the description maps to a
        /// definite outcome. An ambiguous status such as SentToNetwork leaves
        /// the message as Sent, because claiming delivery the network never
        /// confirmed would be worse than admitting uncertainty.
        /// </summary>
        private void ApplyReport(SmsMessage message, string? description, string? timestamp)
        {
            message.ResponseDescription = description;

            var mapped = DeliveryStatusMapper.Map(description);

            if (mapped == null)
            {
                if (!DeliveryStatusMapper.IsRecognised(description))
                {
                    // Worth surfacing: an unmapped status means our mapping
                    // has fallen behind whatever Advanta now sends.
                    _logger.LogWarning(
                        "Unrecognised delivery status '{Description}' for message {MessageId}.",
                        description, message.GatewayMessageId);
                }
                return;
            }

            message.Status = mapped.Value;

            if (mapped == SmsDeliveryStatus.Delivered)
            {
                // Advanta's own timestamp is preferred over ours, since it
                // records when the handset actually received the message
                // rather than when we happened to process the callback.
                if (!string.IsNullOrWhiteSpace(timestamp) && DateTime.TryParse(timestamp, out var parsed))
                {
                    message.DeliveredAtUtc = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
                }
                else
                {
                    message.DeliveredAtUtc = DateTime.UtcNow;
                }
            }
        }
    }
}
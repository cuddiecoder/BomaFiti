using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using BomaFiti.Services.Boma;

namespace BomaFiti.Controllers
{
    /// <summary>
    /// Starts the scheduled billing run. Access requires the server token.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [Route("internal/boma/billing")]
    public class InternalBomaBillingController : ControllerBase
    {
        private readonly IBomaBillingRunService _runs;
        private readonly BomaDbContext _boma;
        private readonly IConfiguration _configuration;
        private readonly ILogger<InternalBomaBillingController> _logger;

        public InternalBomaBillingController(
            IBomaBillingRunService runs,
            BomaDbContext boma,
            IConfiguration configuration,
            ILogger<InternalBomaBillingController> logger)
        {
            _runs = runs;
            _boma = boma;
            _configuration = configuration;
            _logger = logger;
        }

        [HttpPost("run")]
        public async Task<IActionResult> Run(
            [FromQuery] int? companyId,
            [FromHeader(Name = "X-Billing-Token")] string? token,
            CancellationToken ct)
        {
            var expected = _configuration["Boma:BillingToken"];
            if (string.IsNullOrWhiteSpace(expected) || expected.Length < 32)
            {
                return StatusCode(503, "Boma billing is not configured on this server.");
            }

            if (string.IsNullOrWhiteSpace(token) || !SecretMatches(token, expected))
            {
                _logger.LogWarning("Rejected a Boma billing run with an invalid token.");
                return Unauthorized();
            }

            var period = BomaBillingClock.CurrentPeriodStart();

            if (companyId.HasValue)
            {
                var one = await _runs.RunCompanyAsync(companyId.Value, period, ct);
                return Ok(new { period, results = new[] { one } });
            }

            var all = await _runs.RunAllAsync(period, ct);
            return Ok(new { period, results = all });
        }

        [HttpPost("preview")]
        public async Task<IActionResult> Preview(
            [FromQuery] string? month,
            [FromQuery] int? companyId,
            [FromHeader(Name = "X-Billing-Token")] string? token,
            CancellationToken ct)
        {
            var expected = _configuration["Boma:BillingToken"];
            if (string.IsNullOrWhiteSpace(expected) || expected.Length < 32)
                return StatusCode(503, "Boma billing is not configured on this server.");
            if (string.IsNullOrWhiteSpace(token) || !SecretMatches(token, expected))
                return Unauthorized();

            var period = BomaBillingClock.CurrentPeriodStart();
            if (!string.IsNullOrWhiteSpace(month))
            {
                if (!DateTime.TryParseExact(month, "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var parsedMonth))
                    return BadRequest("Month must use yyyy-MM format.");
                period = new DateTime(parsedMonth.Year, parsedMonth.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            }

            var companyIds = companyId.HasValue
                ? new[] { companyId.Value }
                : await _boma.Properties.AsNoTracking().Select(property => property.CompanyId).Distinct().ToArrayAsync(ct);
            var results = new List<object>();

            foreach (var id in companyIds)
            {
                var activeLeaseCount = await _boma.Leases.AsNoTracking()
                    .CountAsync(lease => lease.IsActive && lease.Unit.Property.CompanyId == id, ct);
                var existingInvoiceCount = await _boma.Invoices.AsNoTracking()
                    .CountAsync(invoice => invoice.CompanyId == id && invoice.PeriodStart == period
                        && invoice.Status != Trustline.Boma.Models.InvoiceStatus.Void, ct);
                var settings = await _boma.CompanySettings.AsNoTracking()
                    .FirstOrDefaultAsync(row => row.CompanyId == id, ct);

                results.Add(new
                {
                    companyId = id,
                    period,
                    activeLeases = activeLeaseCount,
                    existingInvoices = existingInvoiceCount,
                    potentialInvoices = Math.Max(0, activeLeaseCount - existingInvoiceCount),
                    billingRunTimeEAT = settings?.BillingRunTime ?? "08:00",
                    smsNoticesEnabled = settings?.SendInvoiceSms ?? true,
                    emailNoticesEnabled = settings?.SendInvoiceEmail ?? true
                });
            }

            return Ok(new { previewOnly = true, period, timezone = "Africa/Nairobi", results });
        }

        private static bool SecretMatches(string supplied, string expected)
        {
            var suppliedBytes = System.Text.Encoding.UTF8.GetBytes(supplied);
            var expectedBytes = System.Text.Encoding.UTF8.GetBytes(expected);
            return suppliedBytes.Length == expectedBytes.Length &&
                System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes);
        }
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using Trustline.Boma.Services;

namespace BomaFiti.Services.Boma
{
    public record BomaBillingRunSummary(
        int CompanyId,
        DateTime PeriodStart,
        int Created,
        int Skipped,
        int Failed,
        int NoticesSent,
        int NoticesFailed,
        string? Message = null);

    public interface IBomaBillingRunService
    {
        Task<IReadOnlyList<BomaBillingRunSummary>> RunAllAsync(DateTime period, CancellationToken ct = default);

        Task<BomaBillingRunSummary> RunCompanyAsync(int companyId, DateTime period, CancellationToken ct = default);
    }

    public static class BomaBillingClock
    {
        // Windows uses "E. Africa Standard Time"; Linux uses "Africa/Nairobi".
        public static TimeZoneInfo Nairobi()
        {
            foreach (var id in new[] { "E. Africa Standard Time", "Africa/Nairobi" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
            }
            throw new InvalidOperationException("East Africa Time could not be resolved on this server.");
        }

        public static DateTime CurrentPeriodStart()
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Nairobi());
            return new DateTime(local.Year, local.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        }
    }

    /// <summary>
    /// Runs the monthly billing for every active lease in a company, then
    /// sends the invoice notices. The unique BomaBillingRun row and the invoice
    /// unique index make a rerun safe: existing invoices are skipped, and the
    /// notice unique index prevents a second SMS or email.
    /// </summary>
    public class BomaBillingRunService : IBomaBillingRunService
    {
        private readonly BomaDbContext _db;
        private readonly IInvoiceGenerator _generator;
        private readonly IBomaInvoiceNotifier _notifier;
        private readonly ILogger<BomaBillingRunService> _logger;

        public BomaBillingRunService(
            BomaDbContext db,
            IInvoiceGenerator generator,
            IBomaInvoiceNotifier notifier,
            ILogger<BomaBillingRunService> logger)
        {
            _db = db;
            _generator = generator;
            _notifier = notifier;
            _logger = logger;
        }

        public async Task<IReadOnlyList<BomaBillingRunSummary>> RunAllAsync(
            DateTime period, CancellationToken ct = default)
        {
            var companyIds = await _db.Properties.AsNoTracking()
                .Select(p => p.CompanyId)
                .Distinct()
                .ToListAsync(ct);

            var results = new List<BomaBillingRunSummary>();
            foreach (var companyId in companyIds)
            {
                try
                {
                    results.Add(await RunCompanyAsync(companyId, period, ct));
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Boma billing run failed for company {CompanyId}.", companyId);
                    results.Add(new BomaBillingRunSummary(companyId, period, 0, 0, 0, 0, 0,
                        "The run failed before it could finish."));
                }
            }

            return results;
        }

        public async Task<BomaBillingRunSummary> RunCompanyAsync(
            int companyId, DateTime period, CancellationToken ct = default)
        {
            var periodStart = FirstOfMonth(period);

            var run = await _db.BillingRuns
                .FirstOrDefaultAsync(r => r.CompanyId == companyId && r.PeriodStart == periodStart, ct);

            if (run != null && run.Status == BomaBillingRunStatus.Completed)
            {
                return ToSummary(run, "This month has already been billed.");
            }

            if (run != null && run.Status == BomaBillingRunStatus.Running
                && run.StartedAtUtc > DateTime.UtcNow.AddHours(-2))
            {
                return ToSummary(run, "A billing run for this month is already in progress.");
            }

            if (run == null)
            {
                run = new BomaBillingRun
                {
                    CompanyId = companyId,
                    PeriodStart = periodStart,
                    StartedAtUtc = DateTime.UtcNow,
                    Status = BomaBillingRunStatus.Running
                };
                _db.BillingRuns.Add(run);

                try
                {
                    await _db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                    // Another worker created it between our read and insert.
                    _db.ChangeTracker.Clear();
                    run = await _db.BillingRuns
                        .FirstAsync(r => r.CompanyId == companyId && r.PeriodStart == periodStart, ct);
                    return ToSummary(run, "A billing run for this month is already in progress.");
                }
            }
            else
            {
                run.Status = BomaBillingRunStatus.Running;
                run.StartedAtUtc = DateTime.UtcNow;
                run.CompletedAtUtc = null;
                run.InvoicesCreated = 0;
                run.InvoicesSkipped = 0;
                run.InvoicesFailed = 0;
                run.NoticesSent = 0;
                run.NoticesFailed = 0;
                run.Notes = null;
                await _db.SaveChangesAsync(ct);
            }

            var runId = run.Id;
            var created = 0;
            var skipped = 0;
            var failed = 0;
            var noticesSent = 0;
            var noticesFailed = 0;
            var errors = new List<string>();

            try
            {
                var leaseIds = await _db.Leases.AsNoTracking()
                    .Where(l => l.IsActive && l.Unit.Property.CompanyId == companyId)
                    .Select(l => l.Id)
                    .ToListAsync(ct);

                foreach (var leaseId in leaseIds)
                {
                    try
                    {
                        // The generator clears the tracker at the start of each
                        // lease, so nothing from the previous lease leaks into it.
                        var result = await _generator.GenerateForLeaseAsync(
                            companyId, leaseId, periodStart, null, ct);

                        switch (result.Status)
                        {
                            case InvoiceBuildStatus.Created:
                                created++;
                                break;
                            case InvoiceBuildStatus.Skipped:
                                skipped++;
                                break;
                            default:
                                failed++;
                                if (!string.IsNullOrWhiteSpace(result.Message))
                                {
                                    errors.Add(result.Message);
                                }
                                break;
                        }
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        errors.Add($"Lease {leaseId}: {ex.Message}");
                        _logger.LogError(ex, "Invoice generation failed for lease {LeaseId}.", leaseId);
                    }
                }

                // Include invoices that were generated manually earlier in the
                // period; they still need their notice.
                var invoiceIds = await _db.Invoices.AsNoTracking()
                    .Where(i => i.CompanyId == companyId
                             && i.PeriodStart == periodStart
                             && i.Status != InvoiceStatus.Void)
                    .Select(i => i.Id)
                    .ToListAsync(ct);

                foreach (var invoiceId in invoiceIds)
                {
                    try
                    {
                        var notice = await _notifier.NotifyAsync(companyId, invoiceId, ct);
                        noticesSent += notice.Sent;
                        noticesFailed += notice.Failed;
                    }
                    catch (Exception ex)
                    {
                        noticesFailed++;
                        _logger.LogError(ex, "Invoice notice failed for invoice {InvoiceId}.", invoiceId);
                    }
                }

                var reloaded = await _db.BillingRuns.FirstAsync(r => r.Id == runId, ct);
                reloaded.InvoicesCreated = created;
                reloaded.InvoicesSkipped = skipped;
                reloaded.InvoicesFailed = failed;
                reloaded.NoticesSent = noticesSent;
                reloaded.NoticesFailed = noticesFailed;
                reloaded.Status = failed > 0 || noticesFailed > 0
                    ? BomaBillingRunStatus.Partial
                    : BomaBillingRunStatus.Completed;
                reloaded.CompletedAtUtc = DateTime.UtcNow;
                reloaded.Notes = errors.Count == 0
                    ? null
                    : string.Join(" | ", errors.Take(5));

                await _db.SaveChangesAsync(ct);
                return ToSummary(reloaded);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Boma billing run failed for company {CompanyId}.", companyId);
                _db.ChangeTracker.Clear();
                var failedRun = await _db.BillingRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
                if (failedRun != null)
                {
                    failedRun.Status = BomaBillingRunStatus.Failed;
                    failedRun.CompletedAtUtc = DateTime.UtcNow;
                    failedRun.Notes = ex.Message;
                    await _db.SaveChangesAsync(ct);
                    return ToSummary(failedRun);
                }
                throw;
            }
        }

        private static DateTime FirstOfMonth(DateTime date) =>
            new(date.Year, date.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        private static BomaBillingRunSummary ToSummary(BomaBillingRun run, string? message = null) =>
            new(run.CompanyId, run.PeriodStart, run.InvoicesCreated, run.InvoicesSkipped,
                run.InvoicesFailed, run.NoticesSent, run.NoticesFailed, message);
    }
}

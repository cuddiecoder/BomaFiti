using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.Communications.Controllers
{
    /// <summary>
    /// Delivery and usage reporting for a tenant company.
    ///
    /// Everything here is scoped to the effective company, so a tenant sees
    /// only their own traffic - and a SuperAdmin in support mode sees exactly
    /// what that tenant would see, which is the point of support mode.
    /// </summary>
    [Area("Communications")]
    [Authorize(Policy = "ModuleAccess:communications")]
    [Authorize(Policy = "AreaAccess:communications:reports")]
    public class ReportsController : Controller
    {
        private readonly BomaPlatformDbContext _db;
        private readonly ICurrentCompanyContext _companyContext;

        public ReportsController(BomaPlatformDbContext db, ICurrentCompanyContext companyContext)
        {
            _db = db;
            _companyContext = companyContext;
        }

        public async Task<IActionResult> Index(DateTime? from, DateTime? to, CancellationToken cancellationToken)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var company = await _db.Companies.FindAsync(companyId.Value);
            ViewBag.CompanyName = company?.Name;

            // Default window is the last 30 days. Dates arrive as local dates
            // from the picker and are treated as UTC boundaries - precise
            // timezone handling is not worth the complexity for a report
            // measured in days, but the To date is pushed to end-of-day so
            // "to today" includes today rather than stopping at midnight.
            var toUtc = (to?.Date ?? DateTime.UtcNow.Date).AddDays(1).AddTicks(-1);
            var fromUtc = from?.Date ?? toUtc.Date.AddDays(-29);

            if (fromUtc > toUtc)
            {
                (fromUtc, toUtc) = (toUtc.Date, fromUtc.Date.AddDays(1).AddTicks(-1));
            }

            var model = new SmsReportViewModel { FromUtc = fromUtc, ToUtc = toUtc };

            // Loaded once and aggregated in memory rather than issuing a
            // separate query per statistic. At the volumes involved - a
            // company's messages over a month - this is one round trip
            // instead of six.
            var messages = await _db.SmsMessages
                .AsNoTracking()
                .Where(m => m.CompanyId == companyId
                         && m.CreatedAtUtc >= fromUtc
                         && m.CreatedAtUtc <= toUtc)
                .Select(m => new
                {
                    m.CreatedAtUtc,
                    m.Status,
                    m.ResponseDescription
                })
                .ToListAsync(cancellationToken);

            model.TotalSent = messages.Count;
            model.TotalDelivered = messages.Count(m => m.Status == SmsDeliveryStatus.Delivered);
            model.TotalAwaiting = messages.Count(m => m.Status == SmsDeliveryStatus.Sent);
            model.TotalFailed = messages.Count(m => m.Status == SmsDeliveryStatus.Failed
                                                 || m.Status == SmsDeliveryStatus.Rejected);

            // Every day in the range appears, including days with no traffic.
            // Omitting empty days would compress the x-axis and make a gap in
            // sending look like continuous activity.
            var byDay = messages
                .GroupBy(m => m.CreatedAtUtc.Date)
                .ToDictionary(g => g.Key, g => g.ToList());

            for (var d = fromUtc.Date; d <= toUtc.Date; d = d.AddDays(1))
            {
                if (byDay.TryGetValue(d, out var dayMessages))
                {
                    model.Daily.Add(new DailyVolume(
                        d,
                        dayMessages.Count,
                        dayMessages.Count(m => m.Status == SmsDeliveryStatus.Delivered),
                        dayMessages.Count(m => m.Status == SmsDeliveryStatus.Failed
                                            || m.Status == SmsDeliveryStatus.Rejected)));
                }
                else
                {
                    model.Daily.Add(new DailyVolume(d, 0, 0, 0));
                }
            }

            // Failure reasons matter individually: AbsentSubscriber means the
            // client's contact data is stale, whereas Blacklisted means the
            // recipient opted out. Those imply completely different actions,
            // so a single "failed" count would hide the useful signal.
            model.Failures = messages
                .Where(m => (m.Status == SmsDeliveryStatus.Failed || m.Status == SmsDeliveryStatus.Rejected)
                         && !string.IsNullOrWhiteSpace(m.ResponseDescription))
                .GroupBy(m => m.ResponseDescription!)
                .Select(g => new FailureReason(
                    g.Key,
                    DeliveryStatusMapper.Explain(g.Key),
                    g.Count()))
                .OrderByDescending(f => f.Count)
                .ToList();

            var campaigns = await _db.SmsCampaigns
                .AsNoTracking()
                .Where(c => c.CompanyId == companyId
                         && c.CreatedAtUtc >= fromUtc
                         && c.CreatedAtUtc <= toUtc)
                .Include(c => c.Messages)
                .OrderByDescending(c => c.CreatedAtUtc)
                .Take(100)
                .ToListAsync(cancellationToken);

            model.CampaignCount = campaigns.Count;
            model.TotalUnits = campaigns.Sum(c => c.UnitsCharged);

            model.Campaigns = campaigns.Select(c => new CampaignSummary(
                c.Id,
                string.IsNullOrWhiteSpace(c.Name) ? $"Campaign #{c.Id}" : c.Name,
                c.SentAtUtc,
                c.RecipientCount,
                c.Messages.Count(m => m.Status == SmsDeliveryStatus.Delivered),
                c.Messages.Count(m => m.Status == SmsDeliveryStatus.Failed
                                   || m.Status == SmsDeliveryStatus.Rejected),
                c.Messages.Count(m => m.Status == SmsDeliveryStatus.Sent),
                c.UnitsCharged)).ToList();

            return View(model);
        }
    }
}
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Sms;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Trustline.Boma.Data;
using Trustline.Boma.Models;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:tenants")]
    public sealed class RemindersController : Controller
    {
        private readonly BomaDbContext _db;
        private readonly BomaPlatformDbContext _platformDb;
        private readonly ICurrentCompanyContext _company;
        private readonly ISmsSendService _sms;

        public RemindersController(BomaDbContext db, BomaPlatformDbContext platformDb,
            ICurrentCompanyContext company, ISmsSendService sms)
        {
            _db = db;
            _platformDb = platformDb;
            _company = company;
            _sms = sms;
        }

        [HttpGet]
        public async Task<IActionResult> Index(int? propertyId, int? unitTypeId, decimal minimumArrears = 0,
            string? template = null, string? status = null, CancellationToken ct = default)
        {
            var companyId = await _company.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            status = NormalizeTenantStatus(status);
            var properties = await _db.Properties.AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.Name).ToListAsync(ct);
            var types = await _db.UnitTypes.AsNoTracking()
                .Where(t => t.CompanyId == companyId &&
                    (propertyId == null || _db.Units.Any(u => u.UnitTypeId == t.Id && u.PropertyId == propertyId)))
                .OrderBy(t => t.Name).ToListAsync(ct);
            var settings = await _db.CompanySettings.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);
            template ??= settings?.ArrearsMessageTemplate ??
                "Dear {{name}} house No {{hseno}} balance of {{rentamount}} and water bill {{waterbill}}. Total {{totalbalance}} for {{month}}. {{helpline}}";
            var recipients = await LoadRecipientsAsync(companyId.Value, propertyId, unitTypeId, minimumArrears, status, ct);

            ViewBag.Properties = properties;
            ViewBag.UnitTypes = types;
            ViewBag.Template = template;
            ViewBag.PropertyId = propertyId;
            ViewBag.UnitTypeId = unitTypeId;
            ViewBag.MinimumArrears = minimumArrears;
            ViewBag.Status = status;
            ViewBag.Count = recipients.Count;
            ViewBag.Preview = recipients.Take(5).Select(r => Render(template, r, r.HelpPhone ?? settings?.HelpPhone)).ToList();
            ViewBag.Logs = await _db.ReminderLogs.AsNoTracking()
                .Where(log => log.CompanyId == companyId && (propertyId == null || log.PropertyId == propertyId))
                .OrderByDescending(log => log.SentAtUtc).Take(30).ToListAsync(ct);
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = "AreaAccess:boma:communications")]
        public async Task<IActionResult> Send(int? propertyId, int? unitTypeId, decimal minimumArrears,
            string template, string? status, CancellationToken ct)
        {
            var companyId = await _company.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var property = propertyId.HasValue
                ? await _db.Properties.FirstOrDefaultAsync(p => p.Id == propertyId.Value && p.CompanyId == companyId, ct)
                : null;
            if (propertyId.HasValue && property == null) return NotFound();
            if (minimumArrears < 0 || string.IsNullOrWhiteSpace(template) || template.Length > 2000)
            {
                TempData["ErrorMessage"] = "Enter a message up to 2,000 characters and a non-negative minimum arrears amount.";
                return RedirectToAction(nameof(Index), new { propertyId, unitTypeId, minimumArrears, status });
            }

            status = NormalizeTenantStatus(status);
            if (unitTypeId.HasValue && !await _db.UnitTypes.AnyAsync(type => type.Id == unitTypeId.Value &&
                    type.CompanyId == companyId && (propertyId == null ||
                        _db.Units.Any(unit => unit.UnitTypeId == type.Id && unit.PropertyId == propertyId.Value)), ct))
            {
                TempData["ErrorMessage"] = "Choose a valid house type for this company and property.";
                return RedirectToAction(nameof(Index), new { propertyId, minimumArrears, status });
            }

            var recipients = await LoadRecipientsAsync(companyId.Value, propertyId, unitTypeId, minimumArrears, status, ct);
            if (recipients.Count == 0)
            {
                TempData["ErrorMessage"] = "No tenants with outstanding invoices match these filters.";
                return RedirectToAction(nameof(Index), new { propertyId, unitTypeId, minimumArrears, template, status });
            }

            var settings = await _db.CompanySettings.FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);
            if (settings == null)
            {
                settings = new BomaCompanySettings { CompanyId = companyId.Value };
                _db.CompanySettings.Add(settings);
            }
            settings.ArrearsMessageTemplate = template;
            await _db.SaveChangesAsync(ct);

            var accepted = 0;
            var rejected = 0;
            var attempted = 0;
            var campaignIds = new List<int>();
            string? sendError = null;
            const int batchSize = 1000;
            for (var offset = 0; offset < recipients.Count; offset += batchSize)
            {
                var batch = recipients.Skip(offset).Take(batchSize).ToList();
                var messages = batch.Select((recipient, index) => new CustomMessage(
                    recipient.Phone!, Render(template, recipient, recipient.HelpPhone ?? settings.HelpPhone), index + 1)).ToList();
                var campaignName = $"Boma arrears reminder · {property?.Name ?? "All properties"}";
                if (campaignName.Length > 200) campaignName = campaignName[..200];
                var result = await _sms.SendCustomAsync(companyId.Value,
                    User.FindFirstValue(ClaimTypes.NameIdentifier), messages, campaignName, ct);
                attempted += batch.Count;
                accepted += result.AcceptedCount;
                rejected += result.RejectedCount;
                if (!result.Success) sendError = result.Error;
                if (result.Campaign != null) campaignIds.Add(result.Campaign.Id);

                var messageRows = result.Campaign == null
                    ? new List<SmsMessage>()
                    : await _platformDb.SmsMessages.AsNoTracking()
                        .Where(message => message.SmsCampaignId == result.Campaign.Id).ToListAsync(ct);
                var rowsByPhone = messageRows
                    .GroupBy(message => PhoneNumberNormalizer.Normalize(message.Mobile).Normalized ?? message.Mobile)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
                foreach (var recipient in batch)
                {
                    var normalized = PhoneNumberNormalizer.Normalize(recipient.Phone).Normalized ?? recipient.Phone!;
                    rowsByPhone.TryGetValue(normalized, out var sentMessage);
                    _db.ReminderLogs.Add(new BomaReminderLog
                    {
                        CompanyId = companyId.Value,
                        PropertyId = recipient.PropertyId,
                        UnitTypeId = recipient.UnitTypeId,
                        TenantId = recipient.TenantId,
                        RecipientPhone = recipient.Phone,
                        Message = Render(template, recipient, recipient.HelpPhone ?? settings.HelpPhone),
                        Status = sentMessage?.Status.ToString() ?? (result.Success ? "Submitted" : "Failed"),
                        ProviderReference = sentMessage?.GatewayMessageId ?? result.Campaign?.Id.ToString(),
                        SentByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier),
                        SentAtUtc = DateTime.UtcNow
                    });
                }
                await _db.SaveChangesAsync(ct);
                if (!result.Success) break;
            }

            if (attempted < recipients.Count)
            {
                foreach (var recipient in recipients.Skip(attempted))
                {
                    _db.ReminderLogs.Add(new BomaReminderLog
                    {
                        CompanyId = companyId.Value,
                        PropertyId = recipient.PropertyId,
                        UnitTypeId = recipient.UnitTypeId,
                        TenantId = recipient.TenantId,
                        RecipientPhone = recipient.Phone,
                        Message = Render(template, recipient, recipient.HelpPhone ?? settings.HelpPhone),
                        Status = "Not sent",
                        SentByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier),
                        SentAtUtc = DateTime.UtcNow
                    });
                }
                await _db.SaveChangesAsync(ct);
            }

            if (campaignIds.Count > 0)
            {
                TempData["StatusMessage"] = $"Sent {accepted} reminder(s); {rejected} were rejected." +
                    (attempted < recipients.Count ? $" {recipients.Count - attempted} were not sent." : string.Empty) +
                    (string.IsNullOrWhiteSpace(sendError) ? string.Empty : $" {sendError}");
                return RedirectToAction("Campaign", "Sms", new { area = "Communications", id = campaignIds[^1] });
            }

            TempData["ErrorMessage"] = sendError ?? "The reminders could not be sent. Check the company SMS settings and balance.";
            return RedirectToAction(nameof(Index), new { propertyId, unitTypeId, minimumArrears, template, status });
        }

        private async Task<List<ArrearsRecipient>> LoadRecipientsAsync(int companyId, int? propertyId,
            int? unitTypeId, decimal minimum, string status, CancellationToken ct)
        {
            var query = _db.Invoices.AsNoTracking()
                .Include(invoice => invoice.Lease).ThenInclude(lease => lease.Tenant)
                .Include(invoice => invoice.Lease).ThenInclude(lease => lease.Unit).ThenInclude(unit => unit.Property)
                .Where(invoice => invoice.CompanyId == companyId &&
                    (invoice.Status == InvoiceStatus.Issued || invoice.Status == InvoiceStatus.PartiallyPaid) &&
                    invoice.TotalAmount > invoice.AmountPaid);
            if (propertyId.HasValue) query = query.Where(invoice => invoice.Lease.Unit.PropertyId == propertyId.Value);
            if (unitTypeId.HasValue) query = query.Where(invoice => invoice.Lease.Unit.UnitTypeId == unitTypeId.Value);

            var invoices = await query.ToListAsync(ct);
            return invoices.GroupBy(invoice => invoice.LeaseId).Select(group =>
            {
                var first = group.First();
                var balance = group.Sum(invoice => invoice.TotalAmount - invoice.AmountPaid);
                var water = Math.Min(balance, group.Sum(invoice => Math.Max(0m, invoice.WaterAmount)));
                return new ArrearsRecipient(first.Lease.TenantId, first.Lease.Tenant.Name,
                    first.Lease.Tenant.Phone, first.Lease.Unit.UnitNumber, first.Lease.Unit.Property.Name,
                    first.Lease.Unit.PropertyId, first.Lease.Unit.UnitTypeId, balance,
                    Math.Max(0m, balance - water), water, first.Lease.IsActive, first.Lease.Unit.Property.HelpPhone);
            }).Where(recipient => recipient.Balance >= minimum && !string.IsNullOrWhiteSpace(recipient.Phone) &&
                (status == "All" || (status == "Active" && recipient.LeaseActive) ||
                 (status == "Former" && !recipient.LeaseActive)))
                .OrderByDescending(recipient => recipient.Balance).ToList();
        }

        private static string Render(string template, ArrearsRecipient recipient, string? helpline) => template
            .Replace("{{name}}", recipient.Name, StringComparison.OrdinalIgnoreCase)
            .Replace("{{hseno}}", recipient.Unit, StringComparison.OrdinalIgnoreCase)
            .Replace("{{rentamount}}", recipient.RentBalance.ToString("N2"), StringComparison.OrdinalIgnoreCase)
            .Replace("{{waterbill}}", recipient.WaterBalance.ToString("N2"), StringComparison.OrdinalIgnoreCase)
            .Replace("{{totalbalance}}", recipient.Balance.ToString("N2"), StringComparison.OrdinalIgnoreCase)
            .Replace("{{property}}", recipient.Property, StringComparison.OrdinalIgnoreCase)
            .Replace("{{month}}", DateTime.UtcNow.ToString("MMMM yyyy"), StringComparison.OrdinalIgnoreCase)
            .Replace("{{helpline}}", helpline ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        private static string NormalizeTenantStatus(string? status) => status?.ToLowerInvariant() switch
        {
            "ended" or "former" => "Former",
            "active" or "current" => "Active",
            _ => "All"
        };

        private sealed record ArrearsRecipient(int TenantId, string Name, string? Phone, string Unit,
            string Property, int PropertyId, int UnitTypeId, decimal Balance, decimal RentBalance,
            decimal WaterBalance, bool LeaseActive, string? HelpPhone);
    }
}

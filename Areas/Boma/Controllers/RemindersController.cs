using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using BomaFiti.Services;
using BomaFiti.Services.Sms;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:tenants")]
    public sealed class RemindersController : Controller
    {
        private readonly BomaDbContext _db;
        private readonly ICurrentCompanyContext _company;
        private readonly ISmsSendService _sms;
        public RemindersController(BomaDbContext db, ICurrentCompanyContext company, ISmsSendService sms)
        { _db = db; _company = company; _sms = sms; }

        [HttpGet]
        public async Task<IActionResult> Index(int? propertyId, int? unitTypeId, decimal minimumArrears = 0, string? template = null, CancellationToken ct = default)
        {
            var companyId = await _company.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var properties = await _db.Properties.Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.Name).ToListAsync(ct);
            var types = await _db.UnitTypes.Where(t => t.CompanyId == companyId && (propertyId == null || _db.Units.Any(u => u.UnitTypeId == t.Id && u.PropertyId == propertyId))).OrderBy(t => t.Name).ToListAsync(ct);
            var settings = await _db.CompanySettings.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);
            template ??= settings?.ArrearsMessageTemplate ?? "Dear {{name}} house No {{hseno}} balance of {{rentamount}} and water bill {{waterbill}}. Total {{totalbalance}} for {{month}}. {{helpline}}";
            var recipients = await LoadRecipientsAsync(companyId.Value, propertyId, unitTypeId, minimumArrears, ct);
            ViewBag.Properties = properties; ViewBag.UnitTypes = types; ViewBag.Template = template;
            ViewBag.PropertyId = propertyId; ViewBag.UnitTypeId = unitTypeId; ViewBag.MinimumArrears = minimumArrears;
            var previewHelpline = properties.FirstOrDefault(p => p.Id == propertyId)?.HelpPhone ?? settings?.HelpPhone;
            ViewBag.Count = recipients.Count; ViewBag.Preview = recipients.Take(5).Select(r => Render(template, r, previewHelpline)).ToList();
            ViewBag.Logs = await _db.ReminderLogs.AsNoTracking().Where(l => l.CompanyId == companyId && (propertyId == null || l.PropertyId == propertyId))
                .OrderByDescending(l => l.SentAtUtc).Take(30).ToListAsync(ct);
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Send(int propertyId, int? unitTypeId, decimal minimumArrears, string template, CancellationToken ct)
        {
            var companyId = await _company.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var property = await _db.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && p.CompanyId == companyId, ct);
            if (property == null) return NotFound();
            if (minimumArrears < 0 || string.IsNullOrWhiteSpace(template) || template.Length > 2000)
            {
                TempData["ErrorMessage"] = "Enter a message template up to 2,000 characters and a non-negative minimum arrears amount.";
                return RedirectToAction(nameof(Index), new { propertyId, unitTypeId, minimumArrears });
            }
            var recipients = await LoadRecipientsAsync(companyId.Value, propertyId, unitTypeId, minimumArrears, ct);
            if (recipients.Count == 0)
            {
                TempData["ErrorMessage"] = "No tenants with arrears match these filters.";
                return RedirectToAction(nameof(Index), new { propertyId, unitTypeId, minimumArrears, template });
            }
            var messages = recipients.Where(r => !string.IsNullOrWhiteSpace(r.Phone))
                .Select((r, index) => new CustomMessage(r.Phone!, Render(template, r, property.HelpPhone), index + 1)).ToList();
            var result = await _sms.SendCustomAsync(companyId.Value, User.FindFirstValue(ClaimTypes.NameIdentifier), messages,
                $"Boma arrears reminder · {property.Name}", ct);
            var settings = await _db.CompanySettings.FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);
            if (settings == null) { settings = new BomaCompanySettings { CompanyId = companyId.Value }; _db.CompanySettings.Add(settings); }
            settings.ArrearsMessageTemplate = template;
            foreach (var recipient in recipients)
            {
                _db.ReminderLogs.Add(new BomaReminderLog
                {
                    CompanyId = companyId.Value, PropertyId = propertyId, UnitTypeId = recipient.UnitTypeId,
                    TenantId = recipient.TenantId, RecipientPhone = recipient.Phone,
                    Message = Render(template, recipient, property.HelpPhone ?? settings.HelpPhone),
                    Status = result.Success ? "Submitted" : "Failed",
                    ProviderReference = result.Campaign?.Id.ToString(),
                    SentByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier), SentAtUtc = DateTime.UtcNow
                });
            }
            await _db.SaveChangesAsync(ct);
            TempData[result.Success ? "StatusMessage" : "ErrorMessage"] = result.Success
                ? $"Submitted {result.AcceptedCount} reminder(s); {result.RejectedCount} were rejected."
                : (result.Error ?? "The reminders could not be sent.");
            return RedirectToAction(nameof(Index), new { propertyId, unitTypeId, minimumArrears, template });
        }

        private async Task<List<ArrearsRecipient>> LoadRecipientsAsync(int companyId, int? propertyId, int? unitTypeId, decimal minimum, CancellationToken ct)
        {
            var query = _db.Invoices.AsNoTracking().Include(i => i.Lease).ThenInclude(l => l.Tenant)
                .Include(i => i.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .Where(i => i.CompanyId == companyId && i.Status != InvoiceStatus.Void && i.TotalAmount > i.AmountPaid);
            if (propertyId != null) query = query.Where(i => i.Lease.Unit.PropertyId == propertyId);
            if (unitTypeId != null) query = query.Where(i => i.Lease.Unit.UnitTypeId == unitTypeId);
            var invoices = await query.ToListAsync(ct);
            return invoices.GroupBy(i => i.LeaseId).Select(g =>
            {
                var first = g.First(); var balance = g.Sum(i => i.TotalAmount - i.AmountPaid);
                var water = Math.Min(balance, g.Sum(i => Math.Max(0, i.WaterAmount)));
                return new ArrearsRecipient(first.Lease.TenantId, first.Lease.Tenant.Name, first.Lease.Tenant.Phone,
                    first.Lease.Unit.UnitNumber, first.Lease.Unit.Property.Name, first.Lease.Unit.PropertyId,
                    first.Lease.Unit.UnitTypeId, balance, Math.Max(0, balance - water), water);
            }).Where(r => r.Balance >= minimum && !string.IsNullOrWhiteSpace(r.Phone)).OrderByDescending(r => r.Balance).ToList();
        }

        private static string Render(string template, ArrearsRecipient r, string? helpline) => template
            .Replace("{{name}}", r.Name).Replace("{{hseno}}", r.Unit).Replace("{{rentamount}}", r.RentBalance.ToString("N2"))
            .Replace("{{waterbill}}", r.WaterBalance.ToString("N2")).Replace("{{totalbalance}}", r.Balance.ToString("N2"))
            .Replace("{{property}}", r.Property).Replace("{{month}}", DateTime.UtcNow.ToString("MMMM yyyy"))
            .Replace("{{helpline}}", helpline ?? "");

        private sealed record ArrearsRecipient(int TenantId, string Name, string? Phone, string Unit, string Property,
            int PropertyId, int UnitTypeId, decimal Balance, decimal RentBalance, decimal WaterBalance);
    }
}

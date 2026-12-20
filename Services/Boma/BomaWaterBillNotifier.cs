using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using BomaFiti.Services.Sms;
using BomaFiti.Services.WhatsApp;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using Trustline.Boma.Services;

namespace BomaFiti.Services.Boma;

public sealed record WaterBillSendResult(bool Success, string Message, int? WaterBillId = null);

public interface IBomaWaterBillNotifier
{
    Task<WaterBillSendResult> SendAsync(int companyId, int readingId, BomaNoticeChannel channel,
        string? userId = null, bool resend = false, CancellationToken ct = default);
}

public sealed class BomaWaterBillNotifier(BomaDbContext db, ISmsSendService sms, IEmailSender email,
    IWhatsAppCloudApiClient whatsApp, WhatsAppCompanyOptionsProvider whatsAppOptions,
    ILogger<BomaWaterBillNotifier> logger) : IBomaWaterBillNotifier
{
    public async Task<WaterBillSendResult> SendAsync(int companyId, int readingId, BomaNoticeChannel channel,
        string? userId = null, bool resend = false, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(channel)) return new(false, "Choose SMS, email, or WhatsApp.");
        var reading = await db.WaterMeterReadings.Include(r => r.Unit).ThenInclude(u => u.Property)
            .FirstOrDefaultAsync(r => r.Id == readingId && r.Unit.Property.CompanyId == companyId, ct);
        if (reading == null) return new(false, "Meter reading was not found for this company.");
        if (reading.IsFlagged) return new(false, "Confirm this flagged reading before sending a water bill.");
        if (reading.InvoiceId != null) return new(false, "This water reading is already included on a rent invoice.");

        var month = reading.MonthStart ?? new DateTime(reading.ReadingDate.Year, reading.ReadingDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var monthEnd = month.AddMonths(1).AddTicks(-1);
        var lease = await db.Leases.Include(l => l.Tenant).Include(l => l.Unit).ThenInclude(u => u.Property)
            .FirstOrDefaultAsync(l => l.UnitId == reading.UnitId && l.StartDate <= monthEnd
                && (l.EndDate == null || l.EndDate >= month), ct);
        if (lease == null)
        {
            // A first reading can be recorded for the month before a new tenant
            // moves in. Keep it unbilled so the next month's rent invoice can
            // include the usage instead of creating a separate water receivable.
            var invoiceMonth = new DateTime(month.Year, month.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
            var invoiceMonthEnd = invoiceMonth.AddMonths(1).AddTicks(-1);
            var incomingLease = await db.Leases.AsNoTracking()
                .AnyAsync(l => l.UnitId == reading.UnitId && l.IsActive &&
                    l.StartDate <= invoiceMonthEnd && (l.EndDate == null || l.EndDate >= invoiceMonth), ct);
            if (incomingLease)
                return new(true, $"The {month:MMMM yyyy} water usage will be included with rent on the {invoiceMonth:MMMM yyyy} invoice. No separate water bill was sent.");

            return new(false, "There is no tenant lease for this unit during the reading month or the following invoice month.");
        }

        var bill = await db.WaterBills.Include(b => b.Allocations).ThenInclude(a => a.Payment)
            .FirstOrDefaultAsync(b => b.CompanyId == companyId && b.ReadingId == reading.Id, ct);
        if (bill == null)
        {
            var rate = await db.WaterRateSettings.AsNoTracking()
                .Where(w => w.CompanyId == companyId && (w.PropertyId == lease.Unit.PropertyId || w.PropertyId == null)
                    && w.EffectiveFrom <= monthEnd && (w.EffectiveTo == null || w.EffectiveTo > monthEnd))
                .OrderByDescending(w => w.PropertyId == lease.Unit.PropertyId).ThenByDescending(w => w.EffectiveFrom)
                .Select(w => (decimal?)w.RatePerUnit).FirstOrDefaultAsync(ct);
            if (rate == null) return new(false, $"No water rate is configured for {month:MMMM yyyy}.");
            bill = new WaterBill { CompanyId = companyId, LeaseId = lease.Id, ReadingId = reading.Id,
                UsageMonth = month, Units = reading.UnitsConsumed, Rate = rate.Value,
                Amount = WaterBillingRules.Charge(reading.UnitsConsumed, rate.Value) };
            db.WaterBills.Add(bill);
            await db.SaveChangesAsync(ct);
        }

        var settings = await db.CompanySettings.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == companyId, ct)
            ?? new BomaCompanySettings { CompanyId = companyId };
        var enabled = channel switch
        {
            BomaNoticeChannel.Sms => settings.SendWaterBillSms,
            BomaNoticeChannel.Email => settings.SendWaterBillEmail,
            BomaNoticeChannel.WhatsApp => settings.SendWaterBillWhatsApp,
            _ => false
        };
        if (!enabled) return new(false, $"Water bill delivery by {channel} is disabled in Billing Settings.", bill.Id);

        var notice = await db.WaterBillNotices.FirstOrDefaultAsync(n => n.WaterBillId == bill.Id && n.Channel == channel, ct);
        var recipient = channel == BomaNoticeChannel.Email ? lease.Tenant.Email : lease.Tenant.Phone;
        if (notice == null)
        {
            notice = new BomaWaterBillNotice { WaterBillId = bill.Id, Channel = channel, Recipient = recipient, Status = BomaNoticeStatus.Pending };
            db.WaterBillNotices.Add(notice);
            await db.SaveChangesAsync(ct);
        }
        else if (!resend && notice.Status == BomaNoticeStatus.Sent)
            return new(true, $"The {channel} water bill was already accepted for delivery.", bill.Id);
        else notice.Recipient = recipient;

        if (string.IsNullOrWhiteSpace(recipient)) return await MarkAsync(notice, false, null, "Tenant has no contact for this channel.", bill.Id, ct);
        var previousDue = await db.WaterBills.Include(b => b.Allocations)
            .ThenInclude(a => a.Payment)
            .Where(b => b.LeaseId == lease.Id && b.UsageMonth < bill.UsageMonth)
            .Select(b => new { b.Amount, Paid = b.Allocations.Where(a => a.Payment.Status == PaymentStatus.Posted).Sum(a => (decimal?)a.Amount) ?? 0m })
            .ToListAsync(ct);
        var broughtForward = previousDue.Sum(x => Math.Max(0, x.Amount - x.Paid));
        var amountDue = Math.Max(0, bill.Amount - bill.Paid);
        var totalDue = broughtForward + amountDue;
        var tenantName = BomaInvoicePresentation.TenantDisplayName(lease.Tenant.Name);
        var invariant = CultureInfo.InvariantCulture;

        try
        {
            if (channel == BomaNoticeChannel.Sms)
            {
                var body = $"{settings.InvoiceSenderName}: Water bill for {bill.UsageMonth:MMMM yyyy}, {lease.Unit.Property.Name} Hse {lease.Unit.UnitNumber}. " +
                    $"{bill.Units:N2} units x KSh {bill.Rate:N2} = KSh {bill.Amount:N2}. Prior water balance KSh {broughtForward:N2}; total water due KSh {totalDue:N2}.";
                var sent = await sms.SendCustomAsync(companyId, userId, new[] { new CustomMessage(recipient, body, 1) },
                    $"Water bill {bill.UsageMonth:MMM yyyy}", ct);
                return await MarkAsync(notice, sent.Success, sent.Campaign?.Id.ToString(), sent.Error, bill.Id, ct);
            }
            if (channel == BomaNoticeChannel.Email)
            {
                var subject = $"Water bill for {bill.UsageMonth:MMMM yyyy} - {lease.Unit.Property.Name}, {lease.Unit.UnitNumber}";
                var html = $"<p>Hello {WebUtility.HtmlEncode(tenantName)},</p><p>Your water bill for <b>{bill.UsageMonth:MMMM yyyy}</b> at {WebUtility.HtmlEncode(lease.Unit.Property.Name)}, house {WebUtility.HtmlEncode(lease.Unit.UnitNumber)}:</p>" +
                    $"<p>{bill.Units:N2} units x KSh {bill.Rate:N2} = <b>KSh {bill.Amount:N2}</b>.</p><p>Prior water balance: KSh {broughtForward:N2}<br>Current unpaid amount: KSh {amountDue:N2}<br><b>Total water balance: KSh {totalDue:N2}</b></p>" +
                    $"<p>Previous meter: {reading.PreviousReading:N2}; current meter: {reading.CurrentReading:N2}.</p><p>Contact: {WebUtility.HtmlEncode(settings.HelpPhone ?? "your property manager")}</p>";
                var plain = $"Water bill {bill.UsageMonth:MMMM yyyy}, {lease.Unit.Property.Name}, house {lease.Unit.UnitNumber}. {bill.Units:N2} units x KSh {bill.Rate:N2} = KSh {bill.Amount:N2}. Prior water balance KSh {broughtForward:N2}; total due KSh {totalDue:N2}.";
                var accepted = await email.SendAsync(recipient, lease.Tenant.Name, subject, html, plain);
                return await MarkAsync(notice, accepted, null, accepted ? null : "Email provider did not accept the message.", bill.Id, ct);
            }

            var waOptions = whatsAppOptions.Resolve(settings);
            var result = await whatsApp.SendTemplateAsync(waOptions.WaterBillTemplateName, waOptions.LanguageCode, recipient,
                new[] { tenantName, bill.UsageMonth.ToString("MMMM yyyy", invariant), lease.Unit.UnitNumber,
                    bill.Amount.ToString("0.00", invariant), totalDue.ToString("0.00", invariant) }, waOptions, ct);
            return await MarkAsync(notice, result.Accepted, result.MessageId, result.Error, bill.Id, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Water bill {WaterBillId} {Channel} send failed.", bill.Id, channel);
            return await MarkAsync(notice, false, null, "Message provider request failed.", bill.Id, ct);
        }
    }

    private async Task<WaterBillSendResult> MarkAsync(BomaWaterBillNotice notice, bool accepted, string? reference,
        string? error, int billId, CancellationToken ct)
    {
        notice.Attempts++;
        notice.Status = accepted ? BomaNoticeStatus.Sent : BomaNoticeStatus.Failed;
        notice.ProviderReference = reference;
        notice.Error = accepted ? null : error;
        if (accepted) notice.SentAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return new(accepted, accepted ? $"Water bill {notice.Channel} message accepted for delivery. Total water due: KSh {await CurrentBalanceAsync(billId, ct):N2}." : $"Water bill {notice.Channel} send failed: {error}", billId);
    }

    private async Task<decimal> CurrentBalanceAsync(int billId, CancellationToken ct)
    {
        var balance = await db.WaterBills.Where(b => b.Id == billId).Select(b => (decimal?)(b.Amount - b.Allocations
            .Where(a => a.Payment.Status == PaymentStatus.Posted).Sum(a => (decimal?)a.Amount))).FirstOrDefaultAsync(ct);
        return Math.Max(0, balance ?? 0);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using Trustline.Boma.Services;
using BomaFiti.Services.Sms;
using BomaFiti.Services.WhatsApp;

namespace BomaFiti.Services.Boma;

public record BomaPaymentReceiptResult(int Sent, int Failed, int Skipped, string? Details = null);

public interface IBomaPaymentReceiptNotifier
{
    Task<BomaPaymentReceiptResult> SendAsync(int companyId, int paymentId, bool resend = false,
        bool sendSms = true, bool sendEmail = true, CancellationToken ct = default, bool sendWhatsApp = true);
}

public class BomaPaymentReceiptNotifier : IBomaPaymentReceiptNotifier
{
    private readonly BomaDbContext _db;
    private readonly ISmsSendService _sms;
    private readonly IEmailSender _email;
    private readonly IWhatsAppCloudApiClient _whatsApp;
    private readonly WhatsAppCompanyOptionsProvider _whatsAppOptions;
    private readonly ILogger<BomaPaymentReceiptNotifier> _logger;

    public BomaPaymentReceiptNotifier(BomaDbContext db, ISmsSendService sms, IEmailSender email,
        ILogger<BomaPaymentReceiptNotifier> logger, IWhatsAppCloudApiClient whatsApp,
        WhatsAppCompanyOptionsProvider whatsAppOptions)
    {
        _db = db;
        _sms = sms;
        _email = email;
        _whatsApp = whatsApp;
        _whatsAppOptions = whatsAppOptions;
        _logger = logger;
    }

    public async Task<BomaPaymentReceiptResult> SendAsync(int companyId, int paymentId, bool resend = false,
        bool sendSms = true, bool sendEmail = true, CancellationToken ct = default, bool sendWhatsApp = true)
    {
        var payment = await _db.Payments
            .Include(p => p.Lease).ThenInclude(l => l!.Tenant)
            .Include(p => p.Lease).ThenInclude(l => l!.Unit).ThenInclude(u => u.Property)
            .Include(p => p.Allocations).ThenInclude(a => a.Invoice)
            .Include(p => p.Allocations).ThenInclude(a => a.WaterBill)
            .FirstOrDefaultAsync(p => p.Id == paymentId && p.CompanyId == companyId, ct);
        if (payment == null || payment.Lease == null)
            return new BomaPaymentReceiptResult(0, 0, 1, "The payment has no matched tenant; no receipt was sent.");
        if (payment.Status != PaymentStatus.Posted)
            return new BomaPaymentReceiptResult(0, 0, 1, "A reversed payment cannot receive a payment receipt.");
        if (!sendSms && !sendEmail && !sendWhatsApp)
            return new BomaPaymentReceiptResult(0, 0, 1, "Select SMS, email, WhatsApp, or any combination.");

        var settings = await _db.CompanySettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.CompanyId == companyId, ct)
            ?? new BomaCompanySettings { CompanyId = companyId };
        var sent = 0;
        var failed = 0;
        var skipped = 0;
        var details = new System.Collections.Generic.List<string>();

        if (sendSms && (resend || settings.SendPaymentReceiptSms))
            await SendChannelAsync(BomaNoticeChannel.Sms);
        else if (sendSms) { skipped++; details.Add("SMS receipt is disabled in billing settings."); }

        if (sendEmail && (resend || settings.SendPaymentReceiptEmail))
            await SendChannelAsync(BomaNoticeChannel.Email);
        else if (sendEmail) { skipped++; details.Add("Email receipt is disabled in billing settings."); }

        if (sendWhatsApp && (resend || settings.SendPaymentReceiptWhatsApp))
            await SendChannelAsync(BomaNoticeChannel.WhatsApp);
        else if (sendWhatsApp) { skipped++; details.Add("WhatsApp receipt is disabled in billing settings."); }

        return new BomaPaymentReceiptResult(sent, failed, skipped, string.Join(" ", details));

        async Task SendChannelAsync(BomaNoticeChannel channel)
        {
            var recipient = channel == BomaNoticeChannel.Email ? payment.Lease.Tenant.Email : payment.Lease.Tenant.Phone;
            var notice = await GetOrCreateNoticeAsync(payment, channel, recipient, ct);
            if (!resend && notice.Status == BomaNoticeStatus.Sent)
            {
                skipped++;
                details.Add($"{channel} receipt was already sent.");
                return;
            }
            if (string.IsNullOrWhiteSpace(recipient))
            {
                await MarkAsync(notice, BomaNoticeStatus.Skipped, null, "Tenant has no contact for this channel.", ct);
                skipped++;
                details.Add($"{channel} skipped: tenant contact is missing.");
                return;
            }

            try
            {
                bool accepted;
                string? providerReference = null;
                if (channel == BomaNoticeChannel.Sms)
                {
                    var body = BomaPaymentReceiptText.Build(payment.Lease.Tenant.Name, payment.ReceiptNumber,
                        payment.Amount, payment.ReceivedDate, payment.BalanceAfterPayment, payment.ExternalReference);
                    var result = await _sms.SendCustomAsync(companyId, null,
                        new[] { new CustomMessage(recipient, body, 1) }, $"Boma payment receipt {payment.ReceiptNumber}", ct);
                    accepted = result.Success;
                    providerReference = result.Campaign?.Id.ToString();
                    if (!accepted) notice.Error = result.Error ?? "The SMS provider did not accept the receipt.";
                }
                else if (channel == BomaNoticeChannel.Email)
                {
                    var lines = payment.Allocations.OrderBy(a => a.Invoice?.PeriodStart ?? a.WaterBill?.UsageMonth)
                        .Select(a => new PaymentAllocationLine(a.Invoice?.InvoiceNumber ?? $"Water {a.WaterBill?.UsageMonth:MMM yyyy}", a.Amount,
                            a.Invoice?.Status == InvoiceStatus.Paid || (a.WaterBill != null && a.WaterBill.Amount <= a.WaterBill.Paid + a.Amount))).ToList();
                    var (subject, html, plain) = EmailTemplates.BomaPaymentReceipt(
                        BomaInvoicePresentation.TenantDisplayName(payment.Lease.Tenant.Name),
                        payment.Lease.Unit.Property.Name, payment.Lease.Unit.UnitNumber,
                        payment.ReceiptNumber, payment.Amount, payment.ReceivedDate,
                        payment.Method.ToString(), payment.ExternalReference, lines,
                        payment.UnallocatedAmount, payment.BalanceAfterPayment, settings.InvoiceSenderName);
                    accepted = await _email.SendAsync(recipient, payment.Lease.Tenant.Name, subject, html, plain);
                    if (!accepted) notice.Error = "The email provider did not accept the receipt.";
                }
                else
                {
                    var waOptions = _whatsAppOptions.Resolve(settings);
                    var result = await _whatsApp.SendTemplateAsync(waOptions.ReceiptTemplateName,
                        waOptions.LanguageCode, recipient, new[]
                        {
                            BomaInvoicePresentation.TenantDisplayName(payment.Lease.Tenant.Name), payment.ReceiptNumber,
                            payment.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                            payment.ReceivedDate.ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
                            (payment.BalanceAfterPayment ?? 0m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        }, waOptions, ct);
                    accepted = result.Accepted;
                    providerReference = result.MessageId;
                    if (!accepted) notice.Error = result.Error ?? "Meta did not accept the WhatsApp receipt.";
                }

                await MarkAsync(notice, accepted ? BomaNoticeStatus.Sent : BomaNoticeStatus.Failed,
                    providerReference, accepted ? null : notice.Error, ct);
                if (accepted) { sent++; details.Add($"{channel} receipt accepted for delivery."); }
                else { failed++; details.Add($"{channel} receipt failed."); }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Payment receipt {PaymentId} {Channel} send failed.", payment.Id, channel);
                await MarkAsync(notice, BomaNoticeStatus.Failed, null, ex.Message, ct);
                failed++;
                details.Add($"{channel} receipt failed.");
            }
        }
    }

    private async Task<BomaPaymentReceiptNotice> GetOrCreateNoticeAsync(Payment payment,
        BomaNoticeChannel channel, string? recipient, CancellationToken ct)
    {
        var notice = await _db.PaymentReceiptNotices.FirstOrDefaultAsync(n => n.CompanyId == payment.CompanyId
            && n.PaymentId == payment.Id && n.Channel == channel, ct);
        if (notice == null)
        {
            notice = new BomaPaymentReceiptNotice
            {
                CompanyId = payment.CompanyId, PaymentId = payment.Id, Channel = channel,
                Recipient = recipient, Status = BomaNoticeStatus.Pending
            };
            _db.PaymentReceiptNotices.Add(notice);
            await _db.SaveChangesAsync(ct);
        }
        else if (!string.Equals(notice.Recipient, recipient, StringComparison.Ordinal))
        {
            notice.Recipient = recipient;
            await _db.SaveChangesAsync(ct);
        }
        return notice;
    }

    private async Task MarkAsync(BomaPaymentReceiptNotice notice, BomaNoticeStatus status,
        string? reference, string? error, CancellationToken ct)
    {
        notice.Status = status;
        notice.Attempts++;
        notice.ProviderReference = reference;
        notice.Error = error;
        if (status == BomaNoticeStatus.Sent) notice.SentAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }
}

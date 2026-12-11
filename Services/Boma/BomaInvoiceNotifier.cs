using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using BomaFiti.Services;
using BomaFiti.Services.Sms;
using BomaFiti.Services.WhatsApp;
using Trustline.Boma.Services;

namespace BomaFiti.Services.Boma
{
    public record BomaNoticeResult(int Sent, int Failed, int Skipped, string? Details = null);

    public interface IBomaInvoiceNotifier
    {
        Task<BomaNoticeResult> NotifyAsync(int companyId, int invoiceId, CancellationToken ct = default);
        Task<BomaNoticeResult> ResendAsync(int companyId, int invoiceId, CancellationToken ct = default);
        Task<BomaNoticeResult> ResendChannelsAsync(int companyId, int invoiceId, bool sendSms, bool sendEmail, CancellationToken ct = default);
        Task<BomaNoticeResult> ResendChannelsAsync(int companyId, int invoiceId, bool sendSms, bool sendEmail, bool sendWhatsApp, CancellationToken ct = default);
    }

    /// <summary>
    /// Sends the invoice SMS and email after the invoice has been committed.
    /// A failure here never rolls the invoice back, and the unique
    /// (InvoiceId, Channel) row stops a retry from sending twice.
    /// </summary>
    public class BomaInvoiceNotifier : IBomaInvoiceNotifier
    {
        private readonly BomaDbContext _db;
        private readonly ISmsSendService _sms;
        private readonly IEmailSender _email;
        private readonly IWhatsAppCloudApiClient _whatsApp;
        private readonly ILogger<BomaInvoiceNotifier> _logger;

        public BomaInvoiceNotifier(
            BomaDbContext db,
            ISmsSendService sms,
            IEmailSender email,
            IWhatsAppCloudApiClient whatsApp,
            WhatsAppCompanyOptionsProvider whatsAppOptions,
            ILogger<BomaInvoiceNotifier> logger)
        {
            _db = db;
            _sms = sms;
            _email = email;
            _whatsApp = whatsApp;
            _whatsAppOptions = whatsAppOptions;
            _logger = logger;
        }

        public Task<BomaNoticeResult> NotifyAsync(int companyId, int invoiceId, CancellationToken ct = default) => NotifyCoreAsync(companyId, invoiceId, false, true, true, true, ct);

        public Task<BomaNoticeResult> ResendAsync(int companyId, int invoiceId, CancellationToken ct = default) => NotifyCoreAsync(companyId, invoiceId, true, true, true, true, ct);

        public Task<BomaNoticeResult> ResendChannelsAsync(int companyId, int invoiceId, bool sendSms, bool sendEmail, CancellationToken ct = default) =>
            NotifyCoreAsync(companyId, invoiceId, true, sendSms, sendEmail, false, ct);

        public Task<BomaNoticeResult> ResendChannelsAsync(int companyId, int invoiceId, bool sendSms, bool sendEmail, bool sendWhatsApp, CancellationToken ct = default) =>
            NotifyCoreAsync(companyId, invoiceId, true, sendSms, sendEmail, sendWhatsApp, ct);

        private async Task<BomaNoticeResult> NotifyCoreAsync(int companyId, int invoiceId, bool resend, bool includeSms, bool includeEmail, bool includeWhatsApp, CancellationToken ct)
        {
            if (!includeSms && !includeEmail && !includeWhatsApp)
                return new BomaNoticeResult(0, 0, 1, "Select SMS, email, WhatsApp, or any combination.");
            var invoice = await _db.Invoices
                .Include(i => i.Lines)
                .Include(i => i.Lease).ThenInclude(l => l.Tenant)
                .Include(i => i.Lease).ThenInclude(l => l.Unit).ThenInclude(u => u.Property)
                .Include(i => i.Lease).ThenInclude(l => l.Deposit)
                .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == companyId, ct);

            if (invoice == null) return new BomaNoticeResult(0, 0, 1, "Invoice was not found for this customer.");
            if (invoice.Status == InvoiceStatus.Void || invoice.BalanceDue <= 0)
            {
                return new BomaNoticeResult(0, 0, 1, invoice.Status == InvoiceStatus.Void
                    ? "A void invoice cannot be sent."
                    : "This invoice has no outstanding balance, so no reminder was sent.");
            }

            var settings = await _db.CompanySettings.AsNoTracking()
                .FirstOrDefaultAsync(s => s.CompanyId == companyId, ct)
                ?? new BomaCompanySettings { CompanyId = invoice.CompanyId };

            var sent = 0;
            var failed = 0;
            var skipped = 0;
            var details = new List<string>();

            if (includeSms && settings.SendInvoiceSms)
            {
                var outcome = await NotifySmsAsync(companyId, invoice, settings, resend, ct);
                if (outcome == BomaNoticeStatus.Sent) sent++;
                else if (outcome == BomaNoticeStatus.Failed) failed++;
                else skipped++;
                details.Add(await DescribeNoticeAsync(companyId, invoiceId, BomaNoticeChannel.Sms, "SMS", ct));
            }
            else if (includeSms) { skipped++; details.Add("SMS skipped: sending is disabled in Billing settings."); }

            if (includeEmail && settings.SendInvoiceEmail)
            {
                var outcome = await NotifyEmailAsync(companyId, invoice, settings, resend, ct);
                if (outcome == BomaNoticeStatus.Sent) sent++;
                else if (outcome == BomaNoticeStatus.Failed) failed++;
                else skipped++;
                details.Add(await DescribeNoticeAsync(companyId, invoiceId, BomaNoticeChannel.Email, "Email", ct));
            }
            else if (includeEmail) { skipped++; details.Add("Email skipped: sending is disabled in Billing settings."); }

            if (includeWhatsApp && settings.SendInvoiceWhatsApp)
            {
                var recipient = invoice.Lease.Tenant.Phone;
                var notice = await GetOrCreateNoticeAsync(companyId, invoice.Id, BomaNoticeChannel.WhatsApp, recipient, ct);
                if (!resend && (notice.Status == BomaNoticeStatus.Sent || notice.Status == BomaNoticeStatus.Skipped)) skipped++;
                else
                {
                    var due = invoice.BalanceDue.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                    var companyWaOptions = _whatsAppOptions.Resolve(settings);
                    var outcome = await NotifyWhatsAppAsync(notice, recipient, new[]
                    {
                        BomaInvoicePresentation.TenantDisplayName(invoice.Lease.Tenant.Name), invoice.InvoiceNumber,
                        invoice.Lease.Unit.UnitNumber, due, invoice.DueDate.ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)
                    }, companyWaOptions.InvoiceTemplateName, companyWaOptions, ct);
                    if (outcome == BomaNoticeStatus.Sent) sent++; else if (outcome == BomaNoticeStatus.Failed) failed++; else skipped++;
                }
                details.Add(await DescribeNoticeAsync(companyId, invoiceId, BomaNoticeChannel.WhatsApp, "WhatsApp", ct));
            }
            else if (includeWhatsApp) { skipped++; details.Add("WhatsApp invoice sending is disabled in Billing settings."); }

            return new BomaNoticeResult(sent, failed, skipped, string.Join(" ", details));
        }

        private readonly WhatsAppCompanyOptionsProvider _whatsAppOptions;

        private async Task<BomaNoticeStatus> NotifyWhatsAppAsync(BomaInvoiceNotice notice, string? recipient,
            IReadOnlyCollection<string> parameters, string? templateName, WhatsAppCloudApiOptions companyOptions, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(recipient))
                return await MarkAsync(notice, BomaNoticeStatus.Skipped, null, "Tenant has no phone number.", ct);
            var result = await _whatsApp.SendTemplateAsync(templateName, companyOptions.LanguageCode, recipient, parameters, companyOptions, ct);
            return await MarkAsync(notice, result.Accepted ? BomaNoticeStatus.Sent : BomaNoticeStatus.Failed,
                result.MessageId, result.Error, ct);
        }

        private async Task<BomaNoticeStatus> NotifySmsAsync(
            int companyId, Invoice invoice, BomaCompanySettings settings, bool resend, CancellationToken ct)
        {
            var phone = invoice.Lease.Tenant.Phone;
            var notice = await GetOrCreateNoticeAsync(companyId, invoice.Id, BomaNoticeChannel.Sms, phone, ct);

            if (!resend && (notice.Status == BomaNoticeStatus.Sent || notice.Status == BomaNoticeStatus.Skipped))
            {
                return notice.Status;
            }

            if (string.IsNullOrWhiteSpace(phone))
            {
                return await MarkAsync(notice, BomaNoticeStatus.Skipped, null, "Tenant has no phone number.", ct);
            }

            try
            {
                var balanceForward = await BomaInvoicePresentation.BalanceForwardAsync(_db, invoice, ct);
                var message = BomaSmsText.Build(
                    new BomaSmsText.InvoiceDetails(
                        invoice.Lease.Tenant.Name,
                        invoice.Lease.Unit.UnitNumber,
                        invoice.Lease.Unit.Property.Name,
                        settings.InvoiceSenderName,
                        invoice.InvoiceNumber,
                        invoice.PeriodStart,
                        invoice.DueDate,
                        invoice.RentAmount,
                        invoice.WaterPreviousReading,
                        invoice.WaterCurrentReading,
                        invoice.WaterUnits,
                        invoice.WaterRate,
                        invoice.WaterAmount,
                        invoice.WaterEstimated,
                        invoice.ChargesAmount,
                        invoice.TotalAmount,
                        invoice.AmountPaid,
                        invoice.BalanceDue,
                        balanceForward.Net,
                        settings.SmsPaymentLine,
                        BomaInvoicePresentation.HelpPhone(invoice.Lease.Unit.Property, settings)));

                var result = await _sms.SendCustomAsync(
                    invoice.CompanyId,
                    null,
                    new List<CustomMessage> { new(phone, message, 1) },
                    $"Boma invoice {invoice.InvoiceNumber}",
                    ct);

                if (result.Success)
                {
                    return await MarkAsync(notice, BomaNoticeStatus.Sent,
                        result.Campaign?.Id.ToString(), null, ct);
                }

                return await MarkAsync(notice, BomaNoticeStatus.Failed, null,
                    result.Error ?? "SMS was not accepted.", ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Invoice SMS failed for invoice {InvoiceId}.", invoice.Id);
                return await MarkAsync(notice, BomaNoticeStatus.Failed, null, ex.Message, ct);
            }
        }

        private async Task<BomaNoticeStatus> NotifyEmailAsync(
            int companyId, Invoice invoice, BomaCompanySettings settings, bool resend, CancellationToken ct)
        {
            var email = invoice.Lease.Tenant.Email;
            var notice = await GetOrCreateNoticeAsync(companyId, invoice.Id, BomaNoticeChannel.Email, email, ct);

            if (!resend && (notice.Status == BomaNoticeStatus.Sent || notice.Status == BomaNoticeStatus.Skipped))
            {
                return notice.Status;
            }

            if (string.IsNullOrWhiteSpace(email))
            {
                return await MarkAsync(notice, BomaNoticeStatus.Skipped, null, "Tenant has no email address.", ct);
            }

            try
            {
                var property = invoice.Lease.Unit.Property;
                var helpPhone = BomaInvoicePresentation.HelpPhone(property, settings);
                var paymentInstructions = BomaInvoicePresentation.PaymentInstructions(property, settings, invoice, helpPhone);
                var balanceForward = await BomaInvoicePresentation.BalanceForwardAsync(_db, invoice, ct);
                var (subject, html, plain) = EmailTemplates.BomaInvoice(
                    BomaInvoicePresentation.TenantDisplayName(invoice.Lease.Tenant.Name),
                    property.Name,
                    invoice.Lease.Unit.UnitNumber,
                    settings.InvoiceSenderName,
                    invoice.InvoiceNumber,
                    invoice.PeriodStart,
                    invoice.DueDate,
                    invoice.RentAmount,
                    invoice.WaterPreviousReading,
                    invoice.WaterCurrentReading,
                    invoice.WaterUnits,
                    invoice.WaterRate,
                    invoice.WaterAmount,
                    invoice.WaterEstimated,
                    invoice.Lines.ToList(),
                    invoice.ChargesAmount,
                    invoice.TotalAmount,
                    invoice.AmountPaid,
                    balanceForward.Arrears,
                    balanceForward.Credit,
                    invoice.Lease.Deposit?.AmountPaid ?? invoice.Lease.DepositAmount,
                    paymentInstructions,
                    helpPhone);

                var ok = await _email.SendAsync(email, invoice.Lease.Tenant.Name, subject, html, plain);
                return await MarkAsync(notice, ok ? BomaNoticeStatus.Sent : BomaNoticeStatus.Failed,
                    null, ok ? null : "The email provider did not accept the message.", ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Invoice email failed for invoice {InvoiceId}.", invoice.Id);
                return await MarkAsync(notice, BomaNoticeStatus.Failed, null, ex.Message, ct);
            }
        }

        private async Task<BomaInvoiceNotice> GetOrCreateNoticeAsync(
            int companyId, int invoiceId, BomaNoticeChannel channel, string? recipient, CancellationToken ct)
        {
            var notice = await _db.InvoiceNotices
                .FirstOrDefaultAsync(n => n.InvoiceId == invoiceId && n.Invoice.CompanyId == companyId && n.Channel == channel, ct);

            if (notice == null)
            {
                notice = new BomaInvoiceNotice
                {
                    InvoiceId = invoiceId,
                    Channel = channel,
                    Recipient = recipient,
                    Status = BomaNoticeStatus.Pending
                };
                _db.InvoiceNotices.Add(notice);
                await _db.SaveChangesAsync(ct);
            }
            else if (!string.Equals(notice.Recipient, recipient, StringComparison.Ordinal))
            {
                notice.Recipient = recipient;
            }

            return notice;
        }

        private async Task<string> DescribeNoticeAsync(
            int companyId, int invoiceId, BomaNoticeChannel channel, string label, CancellationToken ct)
        {
            var notice = await _db.InvoiceNotices.AsNoTracking()
                .Where(n => n.InvoiceId == invoiceId && n.Invoice.CompanyId == companyId && n.Channel == channel)
                .Select(n => new { n.Status, n.Error })
                .FirstOrDefaultAsync(ct);
            if (notice == null) return $"{label} was not sent.";
            return notice.Status switch
            {
                BomaNoticeStatus.Sent when channel == BomaNoticeChannel.Sms => "SMS accepted by Advanta; check the SMS delivery log for final delivery status.",
                BomaNoticeStatus.Sent when channel == BomaNoticeChannel.WhatsApp => "WhatsApp message accepted by Meta; this is not a delivery confirmation.",
                BomaNoticeStatus.Sent => "Email accepted by the mail provider.",
                BomaNoticeStatus.Skipped => $"{label} skipped: {notice.Error ?? "no recipient was available"}.",
                BomaNoticeStatus.Failed => $"{label} failed: {notice.Error ?? "provider did not accept it"}.",
                _ => $"{label} status: {notice.Status}."
            };
        }

        private async Task<BomaNoticeStatus> MarkAsync(
            BomaInvoiceNotice notice, BomaNoticeStatus status, string? reference, string? error,
            CancellationToken ct)
        {
            notice.Status = status;
            notice.ProviderReference = reference;
            notice.Error = error;
            notice.Attempts += 1;
            if (status == BomaNoticeStatus.Sent) notice.SentAtUtc = DateTime.UtcNow;

            await _db.SaveChangesAsync(ct);
            return status;
        }
    }
}

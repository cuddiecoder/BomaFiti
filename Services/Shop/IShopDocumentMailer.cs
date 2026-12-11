using Microsoft.Extensions.Options;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using System;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Shop.Documents;
using Trustline.Shop.Models;
using BomaFiti.Services;

namespace BomaFiti.Services.Shop
{
    public record DocumentMailResult(bool Success, string? Error);

    public interface IShopDocumentMailer
    {
        Task<DocumentMailResult> SendAsync(
            Order order,
            DocumentType type,
            OrderPayment? payment = null,
            string? extraMessage = null,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Emails a sales document to the customer with the PDF attached.
    ///
    /// ATTACHED, NOT LINKED. A link would need either a publicly guessable URL
    /// - which would let anyone enumerate other clients' quotations - or a
    /// login the customer does not have and should not need. An attachment
    /// avoids both, and is what someone expects to receive anyway.
    ///
    /// Sends over Zoho SMTP directly via MailKit rather than the platform's
    /// IEmailSender, because that interface has no attachment support. Worth
    /// revisiting if a second attachment case appears; not worth generalising
    /// for one.
    /// </summary>
    public class ShopDocumentMailer : IShopDocumentMailer
    {
        private readonly IShopDocumentGenerator _generator;
        private readonly SellerSettings _seller;
        private readonly EmailSettings _email;
        private readonly ILogger<ShopDocumentMailer> _logger;

        public ShopDocumentMailer(
            IShopDocumentGenerator generator,
            IOptions<SellerSettings> seller,
            IOptions<EmailSettings> email,
            ILogger<ShopDocumentMailer> logger)
        {
            _generator = generator;
            _seller = seller.Value;
            _email = email.Value;
            _logger = logger;
        }

        public async Task<DocumentMailResult> SendAsync(
            Order order,
            DocumentType type,
            OrderPayment? payment = null,
            string? extraMessage = null,
            CancellationToken cancellationToken = default)
        {
            if (order.Customer == null)
            {
                return new DocumentMailResult(false, "The order has no customer loaded.");
            }

            if (string.IsNullOrWhiteSpace(order.Customer.Email))
            {
                return new DocumentMailResult(false, "This customer has no email address on record.");
            }

            var number = NumberFor(order, type, payment);

            if (string.IsNullOrWhiteSpace(number))
            {
                // Sending a document before it has been issued would put a
                // PDF marked DRAFT in front of a client.
                return new DocumentMailResult(false,
                    $"Issue the {Label(type).ToLowerInvariant()} before sending it.");
            }

            byte[] pdf;

            try
            {
                pdf = _generator.Generate(order, type, payment);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not generate {Type} for order {OrderId}.", type, order.Id);
                return new DocumentMailResult(false, "The document could not be generated.");
            }

            var subject = $"{Label(type)} {number} — {_seller.Name}";
            var plain = BuildPlainText(order, type, number, payment, extraMessage);
            var html = BuildHtml(order, type, number, payment, extraMessage);

            if (_email.UseConsoleFallback || string.IsNullOrWhiteSpace(_email.Username))
            {
                _logger.LogWarning(
                    "DOCUMENT EMAIL NOT SENT (console fallback). To: {To} | Subject: {Subject} | PDF: {Size} bytes",
                    order.Customer.Email, subject, pdf.Length);
                return new DocumentMailResult(true, null);
            }

            try
            {
                var message = new MimeMessage();
                message.From.Add(new MailboxAddress(_email.FromName, _email.FromEmail));
                message.To.Add(new MailboxAddress(order.Customer.Name, order.Customer.Email));
                message.Subject = subject;

                var builder = new BodyBuilder
                {
                    HtmlBody = html,
                    TextBody = plain
                };
                builder.Attachments.Add($"{number}.pdf", pdf, new ContentType("application", "pdf"));
                message.Body = builder.ToMessageBody();

                using var client = new SmtpClient();

                var secureOption = _email.SmtpPort == 465
                    ? SecureSocketOptions.SslOnConnect
                    : SecureSocketOptions.StartTls;

                await client.ConnectAsync(_email.SmtpHost, _email.SmtpPort, secureOption, cancellationToken);
                await client.AuthenticateAsync(_email.Username, _email.Password, cancellationToken);
                await client.SendAsync(message, cancellationToken);
                await client.DisconnectAsync(true, cancellationToken);

                _logger.LogInformation(
                    "{Type} {Number} emailed to {Email}.", type, number, order.Customer.Email);
                return new DocumentMailResult(true, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to email {Type} {Number}.", type, number);
                return new DocumentMailResult(false, $"Could not send the email: {ex.Message}");
            }
        }

        private static string Label(DocumentType type) => type switch
        {
            DocumentType.Quotation => "Quotation",
            DocumentType.Invoice => "Tax Invoice",
            DocumentType.DeliveryNote => "Delivery Note",
            DocumentType.Receipt => "Payment Receipt",
            _ => "Document"
        };

        private static string? NumberFor(Order order, DocumentType type, OrderPayment? payment) => type switch
        {
            DocumentType.Quotation => order.QuotationNumber,
            DocumentType.Invoice => order.InvoiceNumber,
            DocumentType.DeliveryNote => order.DeliveryNoteNumber,
            DocumentType.Receipt => payment?.ReceiptNumber ?? order.ReceiptNumber,
            _ => null
        };

        private string BuildPlainText(
            Order order, DocumentType type, string number, OrderPayment? payment, string? extra)
        {
            var name = order.Customer.Name;

            var opening = type switch
            {
                DocumentType.Quotation =>
                    $"Please find attached quotation {number} for your enquiry.\n\n" +
                    (order.QuotationValidUntilUtc != null
                        ? $"This quotation is valid until {order.QuotationValidUntilUtc:dd MMMM yyyy}.\n\n"
                        : "") +
                    "Let us know if you would like to proceed, or if anything needs adjusting.",

                DocumentType.Invoice =>
                    $"Please find attached invoice {number}.\n\n" +
                    $"Amount due: KSh {order.BalanceDue:N2}" +
                    (order.PaymentDueUtc != null ? $", payable by {order.PaymentDueUtc:dd MMMM yyyy}." : "."),

                DocumentType.DeliveryNote =>
                    $"Please find attached delivery note {number} covering the items dispatched to you.",

                DocumentType.Receipt =>
                    $"Thank you for your payment. Receipt {number} is attached.\n\n" +
                    (payment != null ? $"Amount received: KSh {payment.Amount:N2}\n" : "") +
                    (order.BalanceDue > 0
                        ? $"Remaining balance: KSh {order.BalanceDue:N2}"
                        : "This order is now settled in full."),

                _ => $"Please find attached {number}."
            };

            return
$@"Dear {name},

{opening}
{(string.IsNullOrWhiteSpace(extra) ? "" : "\n" + extra + "\n")}
Kind regards,
{_seller.Name}
{_seller.Phone}
{_seller.Email}";
        }

        private string BuildHtml(
            Order order, DocumentType type, string number, OrderPayment? payment, string? extra)
        {
            string Enc(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");

            var body = type switch
            {
                DocumentType.Quotation =>
                    $@"<p>Please find attached quotation <strong>{Enc(number)}</strong> for your enquiry.</p>" +
                    (order.QuotationValidUntilUtc != null
                        ? $@"<p style=""background:#FEF3C7;padding:12px 16px;border-radius:8px;font-size:14px;"">
                              This quotation is valid until <strong>{order.QuotationValidUntilUtc:dd MMMM yyyy}</strong>.
                            </p>"
                        : "") +
                    "<p>Let us know if you would like to proceed, or if anything needs adjusting.</p>",

                DocumentType.Invoice =>
                    $@"<p>Please find attached invoice <strong>{Enc(number)}</strong>.</p>
                       <p style=""background:#F8FAFC;padding:14px 16px;border-radius:8px;"">
                         <span style=""color:#64748B;font-size:13px;"">Amount due</span><br />
                         <strong style=""font-size:20px;"">KSh {order.BalanceDue:N2}</strong>
                         {(order.PaymentDueUtc != null
                             ? $@"<br /><span style=""color:#64748B;font-size:13px;"">by {order.PaymentDueUtc:dd MMMM yyyy}</span>"
                             : "")}
                       </p>",

                DocumentType.DeliveryNote =>
                    $@"<p>Please find attached delivery note <strong>{Enc(number)}</strong> covering the items dispatched to you.</p>",

                DocumentType.Receipt =>
                    $@"<p>Thank you for your payment. Receipt <strong>{Enc(number)}</strong> is attached.</p>
                       <p style=""background:#DCFCE7;padding:14px 16px;border-radius:8px;"">
                         <span style=""color:#15803D;font-size:13px;"">Amount received</span><br />
                         <strong style=""font-size:20px;"">KSh {payment?.Amount ?? 0:N2}</strong>
                       </p>" +
                    (order.BalanceDue > 0
                        ? $@"<p>Remaining balance: <strong>KSh {order.BalanceDue:N2}</strong></p>"
                        : "<p>This order is now settled in full.</p>"),

                _ => $"<p>Please find attached {Enc(number)}.</p>"
            };

            return $@"
<div style=""font-family:-apple-system,Segoe UI,Roboto,Helvetica,Arial,sans-serif;background:#F1F5F9;padding:32px 16px;"">
  <div style=""max-width:560px;margin:0 auto;background:#fff;border-radius:12px;overflow:hidden;border:1px solid #E2E8F0;"">

    <div style=""background:#0A4D8C;padding:20px 26px;"">
      <div style=""color:#fff;font-size:16px;font-weight:700;"">{Enc(_seller.Name)}</div>
    </div>

    <div style=""padding:26px;color:#374151;font-size:15px;line-height:1.7;"">
      <p>Dear {Enc(order.Customer.Name)},</p>
      {body}
      {(string.IsNullOrWhiteSpace(extra) ? "" : $"<p>{Enc(extra)}</p>")}
      <p style=""margin-top:22px;"">Kind regards,<br />
        <strong>{Enc(_seller.Name)}</strong><br />
        <span style=""color:#64748B;font-size:13.5px;"">{Enc(_seller.Phone)} &middot; {Enc(_seller.Email)}</span>
      </p>
    </div>

    <div style=""background:#F8FAFC;padding:14px 26px;border-top:1px solid #E2E8F0;"">
      <span style=""color:#64748B;font-size:12px;"">
        The document is attached to this email as a PDF.
      </span>
    </div>

  </div>
</div>";
        }
    }
}
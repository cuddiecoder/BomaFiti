using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;

namespace BomaFiti.Services
{
    /// <summary>
    /// Sends mail via Zoho's SMTP servers using MailKit. Sending "from" a
    /// verified address on our own domain, through our own mailbox
    /// credentials, avoids the per-sender verification friction (and spam
    /// risk) that came with routing everything through a third-party API
    /// like SendGrid using a personal Gmail address as the sender.
    /// </summary>
    public class ZohoSmtpEmailSender : IEmailSender
    {
        private readonly EmailSettings _settings;
        private readonly ILogger<ZohoSmtpEmailSender> _logger;
        private readonly IWebHostEnvironment _environment;

        public ZohoSmtpEmailSender(IOptions<EmailSettings> settings, ILogger<ZohoSmtpEmailSender> logger,
            IWebHostEnvironment environment)
        {
            _settings = settings.Value;
            _logger = logger;
            _environment = environment;
        }

        public async Task<bool> SendAsync(string toEmail, string toName, string subject, string htmlBody, string plainTextBody)
        {
            if (_settings.UseConsoleFallback && _environment.IsDevelopment())
            {
                _logger.LogInformation("Email console fallback is enabled; no message was sent.");
                return true;
            }

            if (string.IsNullOrWhiteSpace(_settings.Username) || string.IsNullOrWhiteSpace(_settings.Password) ||
                string.IsNullOrWhiteSpace(_settings.SmtpHost))
            {
                _logger.LogError("SMTP is not configured; email was not sent.");
                return false;
            }

            try
            {
                var message = new MimeMessage();
                message.From.Add(new MailboxAddress(_settings.FromName, _settings.FromEmail));
                message.To.Add(new MailboxAddress(toName, toEmail));
                message.Subject = subject;

                var builder = new BodyBuilder
                {
                    HtmlBody = htmlBody,
                    TextBody = plainTextBody
                };
                message.Body = builder.ToMessageBody();

                using var client = new SmtpClient();

                // StartTls on 587 is Zoho's recommended combination. SslOnConnect
                // would be used instead if SmtpPort were set to 465.
                var secureOption = _settings.SmtpPort == 465
                    ? SecureSocketOptions.SslOnConnect
                    : SecureSocketOptions.StartTls;

                await client.ConnectAsync(_settings.SmtpHost, _settings.SmtpPort, secureOption);
                await client.AuthenticateAsync(_settings.Username, _settings.Password);
                await client.SendAsync(message);
                await client.DisconnectAsync(true);

                _logger.LogInformation("Email sent successfully.");
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Email delivery failed through Zoho SMTP.");
                return false;
            }
        }
    }
}

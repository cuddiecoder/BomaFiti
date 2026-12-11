using System.Threading.Tasks;

namespace BomaFiti.Services
{
    /// <summary>
    /// Provider-agnostic email sending. Deliberately kept minimal so the
    /// underlying provider (currently SendGrid) can be swapped without
    /// touching any calling code.
    /// </summary>
    public interface IEmailSender
    {
        /// <returns>
        /// True if the provider accepted the message. False means it did
        /// NOT send - callers should surface that to the user rather than
        /// silently assuming delivery.
        /// </returns>
        Task<bool> SendAsync(string toEmail, string toName, string subject, string htmlBody, string plainTextBody);
    }
}
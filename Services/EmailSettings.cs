namespace BomaFiti.Services
{
    public class EmailSettings
    {
        public string SmtpHost { get; set; } = string.Empty;
        public int SmtpPort { get; set; } = 587;
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string FromEmail { get; set; } = "info@trustlinecyber.co.ke";
        public string FromName { get; set; } = "Trustline Cyber & Cloud Group";

        /// <summary>
        /// Allows message-free console fallback in development.
        /// </summary>
        public bool UseConsoleFallback { get; set; }
    }
}

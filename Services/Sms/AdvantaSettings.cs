namespace BomaFiti.Services.Sms
{
    /// <summary>
        /// Advanta gateway behavior and request limits.
    ///
        /// Credentials and API domains are stored separately for each SMS account.
    /// </summary>
    public class AdvantaSettings
    {
        /// <summary>
        /// Legacy configuration value. Account-level SMS requests use each
        /// account's saved base URL instead.
        /// </summary>
        public string BaseUrl { get; set; } = string.Empty;

        public string ApiKey { get; set; } = string.Empty;

        public string PartnerId { get; set; } = string.Empty;

        /// <summary>
        /// When true, no HTTP call is made - sends are logged and reported as
        /// successful. Lets the full pipeline (validation, billing, ledger,
        /// outbox) be exercised locally without spending real units.
        ///
        /// This MUST be false in production. It is deliberately a separate
        /// flag rather than being inferred from a missing API key, so that a
        /// misconfigured production environment fails loudly instead of
        /// silently pretending to send.
        /// </summary>
        public bool UseSandbox { get; set; }

        /// <summary>
        /// Advanta's documented cap on recipients per request. Configurable
        /// rather than hardcoded in case the limit changes, but defaults to
        /// the documented 1000.
        /// </summary>
        public int MaxRecipientsPerRequest { get; set; } = 1000;
    }
}

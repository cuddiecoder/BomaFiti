namespace BomaFiti.Services.Sms
{
    /// <summary>
    /// Advanta gateway configuration.
    ///
    /// NOTE on credentials: the ApiKey/PartnerId here are legacy fallbacks.
    /// Real credentials now live per-tenant on SmsAccount, and Boma Fiti's own
    /// reseller credentials live in the PlatformSettings table so they can be
    /// rotated from the UI. These config values remain only so a completely
    /// unconfigured environment has something to fall back on.
    /// </summary>
    public class AdvantaSettings
    {
        /// <summary>
        /// Base URL of the white-label platform, e.g.
        /// https://sms.trustlinecyber.co.ke
        /// Stored without a trailing slash; the client normalises either way.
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

        /// <summary>What Trustline pays Advanta per unit, in KSh. Used for margin reporting.</summary>
        public decimal CostRatePerUnit { get; set; } = 0.20m;
    }
}
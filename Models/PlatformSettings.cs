using System;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    /// <summary>
    /// Platform-wide settings for Boma Fiti's own reseller account with
    /// Advanta. Deliberately a single-row table rather than configuration
    /// file entries, so credentials can be rotated from the UI without a
    /// redeploy - which matters here because these will change once
    /// Boma Fiti's own reseller approval comes through and the account
    /// switches over from the one being used for testing.
    ///
    /// SINGLE ROW: enforced by convention (Id is always 1) rather than by a
    /// database constraint. Every read uses GetOrCreateAsync, so a second
    /// row is never created by the application - and if one somehow appeared,
    /// the lowest Id wins deterministically rather than the result depending
    /// on row order.
    ///
    /// SECURITY: as with tenant API keys, credentials here are stored in
    /// plain text for now. This one carries a LARGER blast radius than a
    /// tenant key - the reseller key can credit any child account - so it is
    /// the more important of the two to encrypt before production. The
    /// properties are strings either way, so adding encryption later requires
    /// no schema change.
    /// </summary>
    public class PlatformSettings
    {
        public int Id { get; set; }

        /// <summary>
        /// Base URL of the white-label Advanta platform, e.g.
        /// https://sms.trustlinecyber.co.ke - Advanta issue a subdomain
        /// pointing at their servers, and the API lives under it.
        /// </summary>
        [MaxLength(200)]
        [Display(Name = "Advanta base URL")]
        public string? AdvantaBaseUrl { get; set; }

        /// <summary>Boma Fiti's own reseller API key.</summary>
        [MaxLength(500)]
        [Display(Name = "Reseller API key")]
        public string? AdvantaApiKey { get; set; }

        /// <summary>Boma Fiti's own reseller Partner ID.</summary>
        [MaxLength(100)]
        [Display(Name = "Reseller Partner ID")]
        public string? AdvantaPartnerId { get; set; }

        /// <summary>
        /// Boma Fiti's own sender ID, used for any platform-level messages
        /// sent under its own name rather than a tenant's.
        /// </summary>
        [MaxLength(20)]
        [Display(Name = "Boma Fiti sender ID")]
        public string? AdvantaSenderId { get; set; }

        /// <summary>
        /// Boma Fiti's own Advanta AIRTIME credentials - separate from
        /// AdvantaApiKey/AdvantaPartnerId above, which are for SMS. Airtime
        /// authenticates completely differently: App-Key/App-Token as HTTP
        /// headers, issued from Advanta's Utility Apps rather than the
        /// Partner account SMS uses. Kept here rather than on a synthetic
        /// SmsAccount row, because this is genuinely Boma Fiti's own
        /// configuration, not a tenant's.
        /// </summary>
        public string? AirtimeAppKey { get; set; }

        public string? AirtimeAppToken { get; set; }

        /// <summary>
        /// What Trustline pays Advanta per unit. From the partner list this
        /// is 0.20 for the reseller account, versus the 0.80 charged on to
        /// children - the difference is Trustline's margin.
        /// </summary>
        [Display(Name = "Cost rate (KSh per unit)")]
        public decimal CostRatePerUnit { get; set; } = 0.20m;

        /// <summary>Parent balance from the last getbalance call.</summary>
        public decimal? ParentBalance { get; set; }

        public DateTime? ParentBalanceCheckedAtUtc { get; set; }
        /// <summary>
        /// Secret path segment for the delivery-report webhook.
        ///
        /// Advanta's callback carries no signature, token or shared secret -
        /// it simply POSTs a payload to whatever URL is configured. The URL
        /// itself is therefore the only thing standing between the endpoint
        /// and the open internet, so it embeds an unguessable value rather
        /// than sitting at a predictable path.
        ///
        /// This is NOT the only protection: the handler also refuses any
        /// report whose messageid does not match a message this platform
        /// actually sent. A leaked URL alone cannot corrupt anything, because
        /// there is nothing for a forged report to attach itself to.
        /// </summary>
        [MaxLength(100)]
        public string? DlrWebhookSecret { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
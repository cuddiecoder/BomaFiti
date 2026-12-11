using System;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    /// <summary>
    /// SuperAdmin form for setting up (or adjusting) a company's SMS and
    /// airtime account.
    ///
    /// Note that the unit BALANCE is deliberately not editable here. Balances
    /// move only through the UnitTransaction ledger - letting an admin type a
    /// new balance directly would bypass the audit trail and make the ledger
    /// and the cached balance disagree. Crediting units is a separate,
    /// explicitly-recorded action.
    /// </summary>
    public class ProvisionSmsAccountViewModel
    {
        public int CompanyId { get; set; }
        public string CompanyName { get; set; } = string.Empty;

        /// <summary>Read-only display of the current ledger balance.</summary>
        public decimal CurrentBalance { get; set; }

        [Required(ErrorMessage = "A sender ID is required before this company can send.")]
        [MaxLength(20)]
        [RegularExpression("^[A-Za-z0-9]+$", ErrorMessage = "Sender ID must be letters and numbers only, no spaces.")]
        [Display(Name = "Sender ID / Shortcode")]
        public string SenderId { get; set; } = string.Empty;

        /// <summary>
        /// The tenant's username on Advanta's platform.
        ///
        /// NOTE: per Advanta's Reseller Credit API docs, childID is the
        /// client's USERNAME (e.g. "RUKANGA"), not the numeric partner ID
        /// shown in the partner list. Using the numeric ID produces
        /// response-code 1005, "The child account is invalid".
        /// </summary>
        [MaxLength(100)]
        [Display(Name = "Advanta child ID (username)")]
        public string? AdvantaChildId { get; set; }

        /// <summary>
        /// This tenant's own Advanta Partner ID - the numeric value from the
        /// partner list, distinct from the childID above.
        /// </summary>
        [MaxLength(100)]
        [Display(Name = "Advanta Partner ID")]
        public string? AdvantaPartnerId { get; set; }

        /// <summary>
        /// This tenant's own Advanta API key. Sends are made with THIS key,
        /// not Boma Fiti's reseller key - each tenant is a separate Partner
        /// with their own credentials.
        /// </summary>
        [MaxLength(500)]
        [Display(Name = "Advanta API key")]
        public string? AdvantaApiKey { get; set; }

        /// <summary>
        /// Airtime App Key. A completely separate credential scheme from SMS:
        /// airtime authenticates with App-Key and App-Token sent as HTTP
        /// headers, issued from Utility Apps rather than the partner account.
        /// A tenant can have working SMS credentials and no airtime access.
        /// </summary>
        [MaxLength(200)]
        [Display(Name = "Airtime App Key")]
        public string? AirtimeAppKey { get; set; }

        /// <summary>
        /// Airtime App Token. Advanta displays this ONCE at generation and
        /// never again, and generating a replacement invalidates every
        /// existing token immediately - so this is not something to regenerate
        /// casually just to check it.
        /// </summary>
        [MaxLength(500)]
        [Display(Name = "Airtime App Token")]
        public string? AirtimeAppToken { get; set; }

        /// <summary>
        /// Kept separate from IsActive on purpose. Airtime moves real money,
        /// so the ability to disburse it is switched on independently of SMS
        /// rather than coming along with it.
        /// </summary>
        [Display(Name = "Airtime disbursement enabled")]
        public bool AirtimeEnabled { get; set; }

        [Required]
        [Range(0.0001, 100, ErrorMessage = "Rate must be greater than zero.")]
        [Display(Name = "Sell rate (KSh per unit)")]
        public decimal SellRatePerUnit { get; set; } = 0.80m;

        [MaxLength(50)]
        [RegularExpression("^[A-Za-z0-9]*$", ErrorMessage = "Paybill reference must be letters and numbers only.")]
        [Display(Name = "M-Pesa paybill account reference")]
        public string? PaybillAccountRef { get; set; }

        [Display(Name = "SMS sending enabled")]
        public bool IsActive { get; set; } = true;

        // ---- Display only; never posted ----
        public decimal? AdvantaReportedBalance { get; set; }
        public DateTime? AdvantaBalanceCheckedAtUtc { get; set; }
    }

    /// <summary>
    /// Form for manually crediting or debiting units. Kept separate from
    /// provisioning because it is a fundamentally different action: one
    /// configures an account, the other moves money-equivalent value and
    /// must always produce a ledger entry.
    /// </summary>
    public class AdjustUnitsViewModel
    {
        public int CompanyId { get; set; }
        public string CompanyName { get; set; } = string.Empty;
        public decimal CurrentBalance { get; set; }

        [Required]
        [Display(Name = "Units")]
        public decimal Units { get; set; }

        /// <summary>
        /// True credits units (a purchase), false debits them (a correction).
        /// Explicit rather than inferred from a negative number, because a
        /// mistyped minus sign should not silently invert the operation.
        /// </summary>
        [Display(Name = "Action")]
        public bool IsCredit { get; set; } = true;

        [Display(Name = "Amount paid (KSh, optional)")]
        public decimal? AmountKes { get; set; }

        [MaxLength(100)]
        [Display(Name = "Reference (e.g. M-Pesa code)")]
        public string? ExternalReference { get; set; }

        [Required(ErrorMessage = "A reason is required so the ledger entry is explainable later.")]
        [MaxLength(500)]
        [Display(Name = "Reason")]
        public string Notes { get; set; } = string.Empty;
    }
}
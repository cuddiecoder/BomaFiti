using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BomaFiti.Models
{
    /// <summary>
    /// A tenant company's SMS account - the local mirror of their Advanta
    /// "child" account, plus the commercial terms Trustline sells to them on.
    ///
    /// IMPORTANT - on balances:
    /// UnitBalance here is Trustline's OWN ledger balance for this company,
    /// NOT a value read back from Advanta. Advanta only knows about the
    /// parent (Trustline) account's real balance. Children buy units from
    /// Trustline at Trustline's sell rate; Trustline buys from Advanta at a
    /// lower cost rate and absorbs the difference as margin. Reading a
    /// child's balance from Advanta would therefore be meaningless here.
    ///
    /// UnitBalance is a cached running total, maintained alongside the
    /// immutable UnitTransaction ledger. The ledger is the source of truth;
    /// this column exists so that showing a balance does not require summing
    /// the entire transaction history on every page load. The two must only
    /// ever be updated together, inside the same database transaction.
    /// </summary>
    public class SmsAccount
    {
        public int Id { get; set; }
        /// <summary>Selected company SMS provider. Advanta is the default built-in gateway.</summary>
        [MaxLength(40)]
        public string SmsProvider { get; set; } = "Advanta";

        /// <summary>Protected JSON configuration for this company's custom HTTP SMS gateway.</summary>
        public string? CustomSmsGatewaySettingsProtected { get; set; }

        public int CompanyId { get; set; }
        public Company Company { get; set; } = null!;

        /// <summary>
        /// The company's child account identifier on Advanta's side.
        ///
        /// NOTE: per Advanta's Reseller Credit API docs, childID is the
        /// client's USERNAME on their platform (e.g. "RURALWATER"), not a
        /// numeric ID. Getting this wrong produces response-code 1005,
        /// "The child account is invalid".
        /// </summary>
        [MaxLength(100)]
        public string? AdvantaChildId { get; set; }

        /// <summary>
        /// This tenant's own Advanta API key.
        ///
        /// Each tenant is registered as a Partner on Trustline's white-label
        /// Advanta platform and issued their own credentials - sends are
        /// therefore made with THIS key, not a shared platform-wide one.
        ///
        /// SECURITY - deliberately stored in plain text for now, which is a
        /// known and accepted gap during development. Anyone with read access
        /// to this database can spend this tenant's SMS credit. This must be
        /// encrypted at rest (ASP.NET Data Protection's IDataProtector is the
        /// natural fit, and is already configured in this app) before the
        /// platform runs anywhere but a local machine. The property is a
        /// string either way, so adding encryption later needs no schema
        /// change - only a change to how it is read and written.
        /// </summary>
        [MaxLength(500)]
        public string? AdvantaApiKey { get; set; }

        /// <summary>This tenant's Advanta Partner ID, paired with the API key above.</summary>
        [MaxLength(100)]
        public string? AdvantaPartnerId { get; set; }

        /// <summary>
        /// This company's own Advanta gateway URL. It is independent of the
        /// platform owner's reseller URL in PlatformSettings.AdvantaBaseUrl.
        /// </summary>
        [MaxLength(200)]
        public string? AdvantaBaseUrl { get; set; }

        /// <summary>
        /// This tenant's Airtime App Key.
        ///
        /// Airtime uses a completely different credential scheme from SMS:
        /// App-Key and App-Token sent as HTTP HEADERS, rather than apikey and
        /// partnerID in the request body. They are generated separately, from
        /// Utility Apps on the Advanta platform, so a tenant can have working
        /// SMS credentials and no airtime access at all.
        /// </summary>
        [MaxLength(200)]
        public string? AirtimeAppKey { get; set; }

        /// <summary>
        /// This tenant's Airtime App Token.
        ///
        /// Advanta displays this ONCE at generation and never again, so a lost
        /// token means generating a new one - which invalidates every existing
        /// token for that app immediately. Worth warning about in the UI,
        /// because regenerating to "check" it would break a working setup.
        ///
        /// Same plain-text caveat as every other credential here: acceptable
        /// during development, must be encrypted before production. This one
        /// carries more weight than the SMS keys - it can disburse real money.
        /// </summary>
        [MaxLength(500)]
        public string? AirtimeAppToken { get; set; }

        /// <summary>
        /// When false, this company cannot disburse airtime even with valid
        /// credentials. Separate from IsActive so airtime can be suspended
        /// without stopping their SMS - the financial exposure is different,
        /// so the controls are too.
        /// </summary>
        public bool AirtimeEnabled { get; set; }
        /// <summary>
                                                /// Advanta's own reported balance for this tenant, from the last
                                                /// getbalance call.
                                                ///
                                                /// This is NOT the same figure as UnitBalance and the two are not
                                                /// expected to match: UnitBalance is what the tenant bought from
                                                /// Trustline at Trustline's sell rate, while this is the raw credit
                                                /// sitting in their Advanta partner account. They are reconciled
                                                /// rather than equated - a large divergence means sends will start
                                                /// failing regardless of what our own ledger says, which is exactly
                                                /// the operational alarm worth surfacing.
                                                /// </summary>
        [Column(TypeName = "decimal(18,4)")]
        public decimal? AdvantaReportedBalance { get; set; }

        public DateTime? AdvantaBalanceCheckedAtUtc { get; set; }

        /// <summary>
        /// The alphanumeric sender name recipients see (e.g. "RURALWATER").
        /// Must be registered/approved on Advanta's side before it can be
        /// used - an unapproved sender ID will have its messages rejected.
        /// </summary>
        [MaxLength(20)]
        public string? SenderId { get; set; }

        /// <summary>
        /// Cached running balance in SMS units. See the class-level note:
        /// this is derived from UnitTransaction and must never be written
        /// to independently of a corresponding ledger row.
        /// </summary>
        [Column(TypeName = "decimal(18,4)")]
        public decimal UnitBalance { get; set; }

        /// <summary>
        /// What this company pays Trustline per unit, in KSh. Held per
        /// company because rates are negotiated individually rather than
        /// being one platform-wide figure.
        ///
        /// Changing this value affects FUTURE purchases only - every
        /// UnitTransaction snapshots the rate that applied at the time, so
        /// historical records stay accurate after a rate change.
        /// </summary>
        [Column(TypeName = "decimal(10,4)")]
        public decimal SellRatePerUnit { get; set; } = 0.80m;

        /// <summary>
        /// The paybill account number this company's customers quote when
        /// topping up via M-Pesa (e.g. "RURALWATER"). Used to match an
        /// incoming payment to the right company, so it must be unique.
        /// </summary>
        [MaxLength(50)]
        public string? PaybillAccountRef { get; set; }

        /// <summary>
        /// When false, this company cannot send messages even if they have
        /// units. Lets Trustline suspend SMS specifically without having to
        /// deactivate the company's entire platform access.
        /// </summary>
        public bool IsActive { get; set; } = true;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public ICollection<UnitTransaction> UnitTransactions { get; set; } = new List<UnitTransaction>();
    }
}

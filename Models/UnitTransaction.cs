using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BomaFiti.Models
{
    /// <summary>
    /// Why a unit balance moved. Kept as an explicit enum rather than a
    /// free-text string so reporting can group reliably and so an unhandled
    /// new case shows up as a compile error rather than a silent mismatch.
    /// </summary>
    public enum UnitTransactionType
    {
        /// <summary>Company bought units (M-Pesa top-up, or manual credit by Trustline).</summary>
        Purchase = 1,

        /// <summary>Units consumed by sending messages.</summary>
        Consumption = 2,

        /// <summary>Units returned after a send failed and was not actually delivered.</summary>
        Refund = 3,

        /// <summary>Manual correction by Trustline (goodwill credit, error fix, etc.).</summary>
        Adjustment = 4
    }

    /// <summary>
    /// An immutable, append-only ledger of every unit movement on an
    /// SmsAccount. This is the FINANCIAL SOURCE OF TRUTH for the module.
    ///
    /// Design rules that must not be broken:
    ///
    /// 1. Rows are NEVER updated or deleted once written. A mistake is
    ///    corrected by appending a compensating Adjustment row, never by
    ///    editing history. This is what makes the balance auditable and
    ///    lets any disputed figure be reconstructed after the fact.
    ///
    /// 2. Every row records BalanceAfter. That makes each row independently
    ///    meaningful and lets a corrupted cached balance on SmsAccount be
    ///    detected (and repaired) by comparison, rather than silently
    ///    drifting unnoticed.
    ///
    /// 3. Rate fields are SNAPSHOTS taken at the moment of the transaction,
    ///    deliberately duplicated here rather than joined from SmsAccount.
    ///    If a company's SellRatePerUnit is renegotiated later, historical
    ///    transactions must still show what was genuinely charged at the
    ///    time - joining live rates would silently rewrite financial history.
    ///
    /// 4. Writing a row and updating SmsAccount.UnitBalance must happen in
    ///    the SAME database transaction. Never one without the other.
    /// </summary>
    public class UnitTransaction
    {
        public int Id { get; set; }

        public int SmsAccountId { get; set; }
        public SmsAccount SmsAccount { get; set; } = null!;

        public UnitTransactionType Type { get; set; }

        /// <summary>
        /// Signed change in units: POSITIVE for Purchase/Refund/credit
        /// Adjustment, NEGATIVE for Consumption/debit Adjustment. Storing
        /// it signed (rather than an unsigned amount plus a direction flag)
        /// means the balance is simply the SUM of this column - no
        /// conditional logic that could be got wrong in one place.
        /// </summary>
        [Column(TypeName = "decimal(18,4)")]
        public decimal Units { get; set; }

        /// <summary>
        /// The account's resulting balance immediately after this row was
        /// applied. See design rule 2 above.
        /// </summary>
        [Column(TypeName = "decimal(18,4)")]
        public decimal BalanceAfter { get; set; }

        /// <summary>
        /// KSh actually paid by the company, for Purchase rows. Null for
        /// Consumption (sending costs units, not money, from the company's
        /// perspective).
        /// </summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal? AmountKes { get; set; }

        /// <summary>
        /// The sell rate applied to this specific transaction - a snapshot,
        /// per design rule 3. Null where no rate applies.
        /// </summary>
        [Column(TypeName = "decimal(10,4)")]
        public decimal? SellRatePerUnit { get; set; }

        /// <summary>
        /// What the units in this row cost Trustline from Advanta, per unit.
        /// Also a snapshot. Recorded on Purchase rows so margin can be
        /// reported accurately per transaction without assuming today's
        /// cost rate applied historically.
        /// </summary>
        [Column(TypeName = "decimal(10,4)")]
        public decimal? CostRatePerUnit { get; set; }

        /// <summary>
        /// External reference for reconciliation - typically the M-Pesa
        /// transaction ID for a Purchase. Indexed and used to enforce
        /// idempotency: the same payment callback arriving twice must never
        /// credit the account twice.
        /// </summary>
        [MaxLength(100)]
        public string? ExternalReference { get; set; }

        /// <summary>
        /// Links a Consumption row back to the campaign that caused it,
        /// where applicable.
        /// </summary>
        public int? SmsCampaignId { get; set; }

        [MaxLength(500)]
        public string? Notes { get; set; }

        /// <summary>
        /// Who performed this, for Adjustment rows made by a human. Null
        /// for system-generated rows (sends, automated top-ups).
        /// </summary>
        [MaxLength(450)]
        public string? PerformedByUserId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
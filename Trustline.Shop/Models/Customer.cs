using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Shop.Models
{
    /// <summary>
    /// Someone the shop sells to.
    ///
    /// DELIBERATELY NOT AN ApplicationUser. A customer receives quotations and
    /// invoices; they never sign in, and most will never have an account of
    /// any kind. Mixing buyers into the platform's Identity store would mean
    /// every quotation recipient becoming a login that has to be secured,
    /// deactivated and audited for no purpose.
    ///
    /// Stored rather than captured per order because the whole point of a
    /// quote-first flow is repeat business - quoting the same client three
    /// times should not mean typing their address three times.
    /// </summary>
    public class Customer
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// The organisation being invoiced, where that differs from the
        /// contact. Invoices are addressed to this when present, because a
        /// company pays the invoice, not the person who requested the quote.
        /// </summary>
        [MaxLength(200)]
        public string? Organisation { get; set; }

        [Required, MaxLength(200)]
        public string Email { get; set; } = string.Empty;

        [MaxLength(30)]
        public string? Phone { get; set; }

        /// <summary>
        /// KRA PIN. Required on a compliant tax invoice for a registered
        /// business customer - without it, they cannot claim the VAT, which
        /// makes the invoice considerably less useful to them.
        /// </summary>
        [MaxLength(30)]
        public string? KraPin { get; set; }

        [MaxLength(300)]
        public string? AddressLine1 { get; set; }

        [MaxLength(300)]
        public string? AddressLine2 { get; set; }

        [MaxLength(100)]
        public string? City { get; set; }

        [MaxLength(100)]
        public string? Country { get; set; } = "Kenya";

        [MaxLength(1000)]
        public string? Notes { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public ICollection<Order> Orders { get; set; } = new List<Order>();
    }
}
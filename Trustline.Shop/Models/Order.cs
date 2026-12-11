using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;

namespace Trustline.Shop.Models
{
    /// <summary>
    /// Where an order sits in the sales cycle.
    ///
    /// This is a QUOTE-FIRST flow, not a checkout: an order exists from the
    /// moment someone asks for a price, long before any money moves. The
    /// states below follow the documents rather than a payment gateway.
    /// </summary>
    public enum OrderStatus
    {
        /// <summary>Being prepared. Not yet sent to the customer.</summary>
        Draft = 1,

        /// <summary>Quotation issued and sent. Awaiting a decision.</summary>
        Quoted = 2,

        /// <summary>Customer accepted. This is now a commitment to supply.</summary>
        Accepted = 3,

        /// <summary>Invoice issued. Payment expected.</summary>
        Invoiced = 4,

        /// <summary>Goods dispatched against a delivery note.</summary>
        Delivered = 5,

        /// <summary>Paid in full and receipted.</summary>
        Paid = 6,

        /// <summary>Customer declined, or the quotation expired unaccepted.</summary>
        Declined = 7,

        Cancelled = 8
    }

    /// <summary>
    /// One order, from enquiry through to payment.
    ///
    /// ONE RECORD, NOT FOUR. A quotation that is accepted becomes an order;
    /// that order is invoiced, delivered and paid. Separate Quotation and
    /// Invoice tables would mean copying line items between them and keeping
    /// the copies in step - which is exactly how an invoice ends up
    /// disagreeing with the quotation it came from.
    ///
    /// The four documents are therefore views of this record at different
    /// points, each with its own number and issue date recorded here.
    /// </summary>
    public class Order
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        public int CustomerId { get; set; }
        public Customer Customer { get; set; } = null!;

        public OrderStatus Status { get; set; } = OrderStatus.Draft;
        /// <summary>True when every line is a service, so there is nothing to deliver.</summary>
        public bool IsServicesOnly => Lines.Count > 0 && Lines.All(l => l.IsService);

        // ---------- Document numbers ----------
        // Assigned when each document is first issued, then never changed.
        // A quotation reissued after an edit keeps its number; reissuing under
        // a new number would leave the customer holding two documents for one
        // conversation with no way to tell which supersedes the other.

        [MaxLength(30)]
        public string? QuotationNumber { get; set; }
        public DateTime? QuotedAtUtc { get; set; }

        /// <summary>
        /// When the quotation stops being honoured. Prices for imported
        /// hardware move with the exchange rate, so an open-ended quote is a
        /// commitment nobody should make.
        /// </summary>
        public DateTime? QuotationValidUntilUtc { get; set; }

        [MaxLength(30)]
        public string? InvoiceNumber { get; set; }
        public DateTime? InvoicedAtUtc { get; set; }
        public DateTime? PaymentDueUtc { get; set; }

        [MaxLength(30)]
        public string? DeliveryNoteNumber { get; set; }
        public DateTime? DeliveredAtUtc { get; set; }

        [MaxLength(30)]
        public string? ReceiptNumber { get; set; }
        public DateTime? PaidAtUtc { get; set; }

        // ---------- Money ----------
        // All snapshotted. Recalculating from live product prices would mean a
        // price change silently rewriting a quotation already in someone's
        // inbox.

        [Column(TypeName = "decimal(18,2)")]
        public decimal SubtotalExVat { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal VatAmount { get; set; }

        /// <summary>Shipping fee, currently added without VAT.</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal DeliveryCharge { get; set; }

        /// <summary>A negotiated reduction, excluding VAT.</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal DiscountAmount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalIncVat { get; set; }

        /// <summary>
        /// How much has actually been received. Separate from TotalIncVat
        /// because part-payment is normal in this kind of trade - a deposit on
        /// order, balance on delivery.
        /// </summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal AmountPaid { get; set; }

        [NotMapped]
        public decimal BalanceDue => TotalIncVat - AmountPaid;

        // ---------- Delivery ----------
        // Copied from the customer at order time rather than joined live: a
        // delivery note must show where the goods actually went, even if the
        // customer's address changes afterwards.

        [MaxLength(300)]
        public string? DeliveryAddressLine1 { get; set; }

        [MaxLength(300)]
        public string? DeliveryAddressLine2 { get; set; }

        [MaxLength(100)]
        public string? DeliveryCity { get; set; }

        [MaxLength(150)]
        public string? DeliveryContactName { get; set; }

        [MaxLength(30)]
        public string? DeliveryContactPhone { get; set; }

        // ---------- Free text ----------

        /// <summary>Shown on the quotation and invoice - payment terms, lead times, conditions.</summary>
        [MaxLength(2000)]
        public string? Notes { get; set; }

        /// <summary>Never shown to the customer.</summary>
        [MaxLength(2000)]
        public string? InternalNotes { get; set; }

        [MaxLength(450)]
        public string? CreatedByUserId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAtUtc { get; set; }

        /// <summary>
        /// When this order was cancelled and reissued, the id of the order that
        /// replaced it.
        ///
        /// A cancelled invoice is not deleted - the number was issued, and a
        /// gap in a sequence an accountant reconciles is worse than a
        /// cancelled entry. The link makes the correction traceable in both
        /// directions rather than leaving two unrelated records.
        /// </summary>
        public int? SupersededByOrderId { get; set; }

        /// <summary>The order this one replaces, where it was created as a correction.</summary>
        public int? SupersedesOrderId { get; set; }

        [MaxLength(500)]
        public string? CancellationReason { get; set; }

        public DateTime? CancelledAtUtc { get; set; }

        [MaxLength(450)]
        public string? CancelledByUserId { get; set; }

        /// <summary>
        /// Whether the priced content is frozen.
        ///
        /// Locked from the moment an invoice is issued, because the client is
        /// holding a PDF stating those figures. Editing the order afterwards
        /// would leave two versions of one tax document in existence with the
        /// same number - which is exactly the situation document numbering is
        /// meant to prevent.
        ///
        /// Delivery details and notes remain editable; a client moving office
        /// should not require voiding an invoice.
        /// </summary>
        [NotMapped]
        public bool IsPricingLocked =>
            !string.IsNullOrWhiteSpace(InvoiceNumber)
            && Status != OrderStatus.Cancelled;

        public ICollection<OrderLine> Lines { get; set; } = new List<OrderLine>();
        public ICollection<OrderPayment> Payments { get; set; } = new List<OrderPayment>();

        /// <summary>
        /// True when the quotation's validity date has passed.
        ///
        /// Deliberately a CALCULATED property rather than a stored status. An
        /// expired quotation is not a state the business enters - it is simply
        /// what the calendar says. Storing it would need a background job to
        /// flip it, and would then be wrong for however long that job took to
        /// run.
        ///
        /// Nothing is auto-declined on expiry either: a client accepting a day
        /// late is usually still welcome, and the decision to honour or requote
        /// belongs to a person.
        /// </summary>
        [NotMapped]
        public bool IsQuotationExpired =>
            QuotationValidUntilUtc != null
            && QuotationValidUntilUtc < DateTime.UtcNow
            && Status == OrderStatus.Quoted;

        /// <summary>
        /// Days until the quotation expires. Negative once past.
        /// Null when no quotation has been issued.
        /// </summary>
        [NotMapped]
        public int? DaysUntilQuotationExpires =>
            QuotationValidUntilUtc == null
                ? null
                : (int)Math.Ceiling((QuotationValidUntilUtc.Value - DateTime.UtcNow).TotalDays);

        /// <summary>
        /// Expiring within a week and not yet accepted - worth a follow-up
        /// call before it lapses.
        /// </summary>
        [NotMapped]
        public bool IsQuotationExpiringSoon =>
            Status == OrderStatus.Quoted
            && DaysUntilQuotationExpires is > 0 and <= 7;
    }

    /// <summary>
    /// One line on an order.
    ///
    /// The product NAME and PRICE are copied here, not joined. A product
    /// renamed or repriced after a quotation was issued must not change what
    /// that quotation says - the customer is holding a PDF, and the system
    /// must agree with it.
    /// </summary>
    public class OrderLine
    {
        public int Id { get; set; }

        public int OrderId { get; set; }
        public Order Order { get; set; } = null!;

        /// <summary>
        /// Nullable on purpose. A quotation can include a one-off item that
        /// is not in the catalogue at all - sourced specially, or a service
        /// line such as installation.
        /// </summary>
        public int? ProductId { get; set; }
        public Product? Product { get; set; }

        [Required, MaxLength(300)]
        public string Description { get; set; } = string.Empty;

        [MaxLength(60)]
        public string? Sku { get; set; }

        /// <summary>
        /// True for a service line: web development, penetration testing,
        /// consulting. A service has no stock and nothing to deliver, so the
        /// delivery note and every stock calculation ignore it. A typed one-off
        /// item that is still physical stays false, because it does need
        /// delivering.
        /// </summary>
        public bool IsService { get; set; }

        /// <summary>What the quantity counts: fixed fee, day, month, licence.</summary>
        [MaxLength(30)]
        public string? Unit { get; set; }

        /// <summary>
        /// The scope of work, printed under the description on quotations and
        /// invoices. Description stays a one-line title.
        /// </summary>
        [MaxLength(4000)]
        public string? Details { get; set; }

        public int Quantity { get; set; } = 1;

        /// <summary>Price per unit, EXCLUDING VAT.</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal UnitPriceExVat { get; set; }

        /// <summary>
        /// The VAT rate applied to this line, as a percentage. Snapshotted so
        /// that a change to the national rate never alters a historical
        /// document - and stored per line because zero-rated and exempt items
        /// can legitimately sit on the same invoice as standard-rated ones.
        /// </summary>
        [Column(TypeName = "decimal(6,3)")]
        public decimal VatRate { get; set; } = 16m;

        [Column(TypeName = "decimal(18,2)")]
        public decimal LineSubtotalExVat { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal LineVatAmount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal LineTotalIncVat { get; set; }

        public int SortOrder { get; set; }
    }

    /// <summary>
    /// A payment received against an order.
    ///
    /// A separate table rather than a single AmountPaid field, because
    /// part-payment is normal here - a deposit and a balance are two events,
    /// each with its own date, method and reference, and a receipt is issued
    /// for each.
    /// </summary>
    public class OrderPayment
    {
        public int Id { get; set; }

        public int OrderId { get; set; }
        public Order Order { get; set; } = null!;

        [Column(TypeName = "decimal(18,2)")]
        public decimal Amount { get; set; }

        /// <summary>M-Pesa, bank transfer, cheque, cash.</summary>
        [MaxLength(50)]
        public string Method { get; set; } = string.Empty;

        /// <summary>M-Pesa code, cheque number, bank reference.</summary>
        [MaxLength(100)]
        public string? Reference { get; set; }

        /// <summary>The receipt issued for this specific payment.</summary>
        [MaxLength(30)]
        public string? ReceiptNumber { get; set; }

        public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;

        [MaxLength(450)]
        public string? RecordedByUserId { get; set; }

        [MaxLength(500)]
        public string? Notes { get; set; }
    }
}

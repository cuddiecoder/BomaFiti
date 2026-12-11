namespace Trustline.Shop.Documents
{
    /// <summary>
    /// Trustline's own details, as they appear on every document.
    ///
    /// Configuration rather than a database record because these change
    /// almost never, and when they do it is a deliberate act - a KRA PIN
    /// typo on a hundred issued invoices is not something to risk behind an
    /// editable form.
    ///
    /// The tax fields are not optional decoration. A Kenyan tax invoice must
    /// carry the supplier's PIN for the customer to claim the VAT, and an
    /// invoice missing it is of considerably less use to a registered buyer.
    /// </summary>
    public class SellerSettings
    {
        public string Name { get; set; } = "Trustline Cyber & Cloud Group";
        public string? AddressLine1 { get; set; }
        public string? AddressLine2 { get; set; }
        public string? City { get; set; }
        public string? Country { get; set; } = "Kenya";
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Website { get; set; }

        /// <summary>Supplier PIN. Required on a compliant tax invoice.</summary>
        public string? KraPin { get; set; }

        /// <summary>Where the VAT registration number differs from the PIN.</summary>
        public string? VatNumber { get; set; }

        /// <summary>Absolute path to a logo file. Omitted from documents when absent rather than failing.</summary>
        public string? LogoPath { get; set; }

        // ---- Payment instructions, printed on invoices ----
        public string? BankName { get; set; }
        public string? BankAccountName { get; set; }
        public string? BankAccountNumber { get; set; }
        public string? BankBranch { get; set; }
        public string? MpesaPaybill { get; set; }
        public string? MpesaAccount { get; set; }

        /// <summary>Standard terms printed at the foot of quotations and invoices.</summary>
        public string? QuotationTerms { get; set; } =
            "Prices are quoted in Kenyan Shillings and exclude VAT unless stated otherwise. " +
            "Goods remain the property of Trustline Cyber & Cloud Group until paid for in full.";

        public string? InvoiceTerms { get; set; } =
            "Payment is due within the stated period. Please quote the invoice number with your payment.";
    }
}
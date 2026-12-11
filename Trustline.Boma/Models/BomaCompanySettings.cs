using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    /// <summary>
    /// One row per company. If a company has no row yet, the defaults below
    /// apply, so billing works before anyone opens the settings screen.
    /// Later billing settings (reminders, send times) belong on this row too.
    /// </summary>
    public class BomaCompanySettings
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        /// <summary>Rent is due on this day of the billing month.</summary>
        [Range(1, 28, ErrorMessage = "Enter a day between 1 and 28.")]
        public int RentDueDay { get; set; } = 5;

        /// <summary>
        /// An invoice issued after the due day has passed (a mid-month move-in,
        /// a final invoice) still gets at least this many days to pay.
        /// </summary>
        [Range(0, 30, ErrorMessage = "Enter a number of days between 0 and 30.")]
        public int MinimumDaysToPay { get; set; } = 3;

        /// <summary>Local time the monthly billing run starts, 24-hour "HH:mm".</summary>
        [Required, MaxLength(5)]
        [RegularExpression(@"^([01]\d|2[0-3]):[0-5]\d$", ErrorMessage = "Use a 24-hour time such as 08:00.")]
        public string BillingRunTime { get; set; } = "08:00";

        public bool SendInvoiceSms { get; set; } = true;

        public bool SendInvoiceEmail { get; set; } = true;

        public bool SendPaymentReceiptSms { get; set; } = true;

        public bool SendPaymentReceiptEmail { get; set; } = true;

        public bool SendInvoiceWhatsApp { get; set; }

        public bool SendPaymentReceiptWhatsApp { get; set; }

        public bool SendWaterBillSms { get; set; } = true;
        public bool SendWaterBillEmail { get; set; } = true;
        public bool SendWaterBillWhatsApp { get; set; } = true;

        [MaxLength(1500)] public string? WhatsAppAccessTokenProtected { get; set; }
        [MaxLength(100)] public string? WhatsAppPhoneNumberId { get; set; }
        [MaxLength(20)] public string WhatsAppGraphApiVersion { get; set; } = "v27.0";
        [MaxLength(100)] public string? WhatsAppInvoiceTemplateName { get; set; }
        [MaxLength(100)] public string? WhatsAppReceiptTemplateName { get; set; }
        [MaxLength(100)] public string? WhatsAppWaterBillTemplateName { get; set; }
        [MaxLength(20)] public string WhatsAppLanguageCode { get; set; } = "en";

        [NotMapped, DataType(DataType.Password)] public string? WhatsAppAccessToken { get; set; }
        [NotMapped] public bool HasWhatsAppAccessToken { get; set; }
        [NotMapped] public bool ClearWhatsAppAccessToken { get; set; }

        /// <summary>Accept C2B rent payments only for properties with an explicit PayBill mapping.</summary>
        public bool EnableMpesaRentReconciliation { get; set; }

        [MaxLength(150)]
        public string InvoiceSenderName { get; set; } = "Boma Fiti";

        /// <summary>Full payment instructions used in the invoice email.</summary>
        [MaxLength(1000)]
        public string? PaymentInstructions { get; set; }

        /// <summary>Short payment line used in the SMS, e.g. "Paybill 123456, acct INV-2026-0001".</summary>
        [MaxLength(160)]
        public string? SmsPaymentLine { get; set; }

        [MaxLength(30)]
        public string? HelpPhone { get; set; }

        [MaxLength(2000)]
        public string? ArrearsMessageTemplate { get; set; }

        [Range(1, 30)]
        public int FinancialRecordRetentionYears { get; set; } = 7;

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}

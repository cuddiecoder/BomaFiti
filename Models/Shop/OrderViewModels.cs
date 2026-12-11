using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Trustline.Shop.Models;

namespace BomaFiti.Models.Shop
{
    public class CustomerViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "A contact name is required.")]
        [MaxLength(200)]
        [Display(Name = "Contact name")]
        public string Name { get; set; } = string.Empty;

        [MaxLength(200)]
        [Display(Name = "Organisation")]
        public string? Organisation { get; set; }

        [Required(ErrorMessage = "An email address is required.")]
        [EmailAddress]
        [MaxLength(200)]
        [Display(Name = "Email")]
        public string Email { get; set; } = string.Empty;

        [MaxLength(30)]
        [Display(Name = "Phone")]
        public string? Phone { get; set; }

        [MaxLength(30)]
        [Display(Name = "KRA PIN")]
        public string? KraPin { get; set; }

        [MaxLength(300)]
        [Display(Name = "Address line 1")]
        public string? AddressLine1 { get; set; }

        [MaxLength(300)]
        [Display(Name = "Address line 2")]
        public string? AddressLine2 { get; set; }

        [MaxLength(100)]
        [Display(Name = "City")]
        public string? City { get; set; }

        [MaxLength(100)]
        [Display(Name = "Country")]
        public string? Country { get; set; } = "Kenya";

        [MaxLength(1000)]
        [Display(Name = "Notes")]
        public string? Notes { get; set; }

        // ---- Display only ----
        public int OrderCount { get; set; }
    }

    /// <summary>
    /// One line as it is being edited. Kept separate from OrderLine because
    /// the form deals in quantity and unit price; the derived totals are
    /// calculated server-side and never accepted from the browser - a posted
    /// line total would be trivially tamperable.
    /// </summary>
    public class OrderLineInput
    {
        public int? Id { get; set; }
        public int? ProductId { get; set; }

        [Required(ErrorMessage = "Every line needs a description.")]
        [MaxLength(300)]
        public string Description { get; set; } = string.Empty;

        [MaxLength(60)]
        public string? Sku { get; set; }

        [Range(1, 100000, ErrorMessage = "Quantity must be at least 1.")]
        public int Quantity { get; set; } = 1;

        [Range(0, 100000000, ErrorMessage = "Enter a valid unit price.")]
        public decimal UnitPriceExVat { get; set; }

        [Range(0, 100)]
        public decimal VatRate { get; set; } = 16m;
        public bool IsService { get; set; }

        [MaxLength(30)]
        public string? Unit { get; set; }

        [MaxLength(4000)]
        public string? Details { get; set; }
    }

    public class OrderEditViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Choose a customer.")]
        [Display(Name = "Customer")]
        public int CustomerId { get; set; }

        public List<OrderLineInput> Lines { get; set; } = new();

        [Range(0, 100000000)]
        [Display(Name = "Shipping fee")]
        public decimal DeliveryCharge { get; set; }

        [Range(0, 100000000)]
        [Display(Name = "Discount (excl. VAT)")]
        public decimal DiscountAmount { get; set; }

        [Display(Name = "Quotation valid for (days)")]
        [Range(1, 365)]
        public int ValidForDays { get; set; } = 30;

        [Display(Name = "Payment terms (days)")]
        [Range(0, 365)]
        public int PaymentTermDays { get; set; } = 30;

        [MaxLength(2000)]
        [Display(Name = "Notes for the customer")]
        public string? Notes { get; set; }

        [MaxLength(2000)]
        [Display(Name = "Internal notes")]
        public string? InternalNotes { get; set; }

        // ---- Delivery ----
        [MaxLength(300)]
        [Display(Name = "Delivery address line 1")]
        public string? DeliveryAddressLine1 { get; set; }

        [MaxLength(300)]
        [Display(Name = "Delivery address line 2")]
        public string? DeliveryAddressLine2 { get; set; }

        [MaxLength(100)]
        [Display(Name = "Delivery city")]
        public string? DeliveryCity { get; set; }

        [MaxLength(150)]
        [Display(Name = "Delivery contact")]
        public string? DeliveryContactName { get; set; }

        [MaxLength(30)]
        [Display(Name = "Delivery phone")]
        public string? DeliveryContactPhone { get; set; }

        // ---- Display only ----
        public OrderStatus Status { get; set; }
        public string? QuotationNumber { get; set; }
        public string? InvoiceNumber { get; set; }
        public string? DeliveryNoteNumber { get; set; }
        public List<Customer>? Customers { get; set; }
        public List<Product>? Products { get; set; }

        /// <summary>
        /// True once an invoice is issued. Drives which fields the form
        /// disables - though the server enforces it regardless, since a
        /// disabled field is a hint to the user, not a control.
        /// </summary>
        public bool IsPricingLocked { get; set; }
    }

    public class RecordPaymentViewModel
    {
        public int OrderId { get; set; }
        public string OrderReference { get; set; } = string.Empty;
        public decimal BalanceDue { get; set; }

        [Required]
        [Range(0.01, 100000000, ErrorMessage = "Enter the amount received.")]
        [Display(Name = "Amount received (KSh)")]
        public decimal Amount { get; set; }

        [Required(ErrorMessage = "How was it paid?")]
        [MaxLength(50)]
        [Display(Name = "Method")]
        public string Method { get; set; } = "M-Pesa";

        [MaxLength(100)]
        [Display(Name = "Reference")]
        public string? Reference { get; set; }

        [Display(Name = "Date received")]
        public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;

        [MaxLength(500)]
        [Display(Name = "Notes")]
        public string? Notes { get; set; }
    }
}

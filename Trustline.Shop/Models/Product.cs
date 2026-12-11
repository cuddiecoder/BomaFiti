using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Shop.Models
{
    /// <summary>
    /// A sellable product.
    ///
    /// NO VARIANTS, deliberately. Size and colour combinations multiply the
    /// schema considerably, and for hardware a different model is simply a
    /// different product. If variants become necessary they attach as a child
    /// table rather than requiring this one to be restructured.
    /// </summary>
    public class Product
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        public int? CategoryId { get; set; }
        public Category? Category { get; set; }

        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [Required, MaxLength(200)]
        public string Slug { get; set; } = string.Empty;

        /// <summary>Shown on listing cards - kept short deliberately.</summary>
        [MaxLength(300)]
        public string? ShortDescription { get; set; }

        /// <summary>Full description for the product page.</summary>
        public string? Description { get; set; }

        [MaxLength(60)]
        public string? Sku { get; set; }

        /// <summary>
        /// Current selling price in KSh.
        ///
        /// Order lines will snapshot this at purchase time. Changing it here
        /// must never alter what a past order shows as having been charged -
        /// the same principle the SMS ledger already follows with its rate
        /// fields, and for the same reason: joining live values would let a
        /// price change silently rewrite sales history.
        /// </summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal Price { get; set; }

        /// <summary>
        /// Optional "was" price for showing a discount. Purely presentational
        /// and never used in a calculation.
        /// </summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal? CompareAtPrice { get; set; }

        /// <summary>
        /// When false the product sells regardless of StockQuantity - right
        /// for made-to-order items. Kept separate from the quantity so that
        /// "unlimited" is stated explicitly rather than encoded as a large
        /// number nobody maintains.
        /// </summary>
        public bool TrackStock { get; set; } = true;

        public int StockQuantity { get; set; }

        /// <summary>
        /// Allows ordering past zero stock. Off by default - overselling a
        /// physical item you cannot ship is a worse experience for a customer
        /// than seeing it marked unavailable.
        /// </summary>
        public bool AllowBackorder { get; set; }

        /// <summary>Hidden from the storefront when false, without deleting the record.</summary>
        public bool IsActive { get; set; } = true;

        /// <summary>Surfaced on the shop home page.</summary>
        public bool IsFeatured { get; set; }

        /// <summary>
        /// Shipping weight in kilograms. Nullable because it only matters once
        /// delivery is priced by weight rather than a flat rate - captured now
        /// so the data exists when that day arrives.
        /// </summary>
        [Column(TypeName = "decimal(10,3)")]
        public decimal? WeightKg { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAtUtc { get; set; }

        public ICollection<ProductImage> Images { get; set; } = new List<ProductImage>();

        /// <summary>
        /// Whether the product can be added to a cart. Defined once here so
        /// the storefront, the cart and the checkout cannot end up disagreeing
        /// about what "available" means.
        /// </summary>
        [NotMapped]
        public bool IsAvailable => IsActive && (!TrackStock || AllowBackorder || StockQuantity > 0);
    }

    /// <summary>
    /// One image for a product.
    ///
    /// A separate table rather than columns on Product, because the number of
    /// images per product genuinely varies - ImageUrl1 through ImageUrl5 would
    /// be both limiting and awkward to reorder.
    /// </summary>
    public class ProductImage
    {
        public int Id { get; set; }

        public int ProductId { get; set; }
        public Product Product { get; set; } = null!;

        /// <summary>
        /// Path relative to wwwroot, e.g. "/uploads/products/abc123.jpg".
        ///
        /// IMPORTANT for the shared-database arrangement: both applications
        /// serve from their own wwwroot, so an image uploaded through the
        /// admin in TrustlineApp is not automatically reachable from the
        /// storefront in TrustlineWeb. Uploads must therefore go somewhere
        /// both can serve - see the note in ShopDbContext.
        /// </summary>
        [Required, MaxLength(300)]
        public string Path { get; set; } = string.Empty;

        [MaxLength(200)]
        public string? AltText { get; set; }

        public int SortOrder { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
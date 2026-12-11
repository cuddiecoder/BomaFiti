using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models.Shop
{
    /// <summary>
    /// Form model for creating and editing categories.
    ///
    /// Separate from the Category entity for the same reason the template
    /// forms are: binding a form directly to an entity makes ASP.NET validate
    /// every property on it, including navigation collections the form never
    /// posts - which produces confusing "field is required" errors about
    /// things the user never saw.
    /// </summary>
    public class CategoryViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Give the category a name.")]
        [MaxLength(150)]
        [Display(Name = "Name")]
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Left blank on create, and generated from the name. Editable
        /// afterwards, but changing it breaks any existing link - the form
        /// says so rather than letting someone discover it later.
        /// </summary>
        [MaxLength(150)]
        [RegularExpression("^[a-z0-9-]*$",
            ErrorMessage = "Use lowercase letters, numbers and hyphens only.")]
        [Display(Name = "URL slug")]
        public string? Slug { get; set; }

        [MaxLength(500)]
        [Display(Name = "Description")]
        public string? Description { get; set; }

        [Display(Name = "Sort order")]
        public int SortOrder { get; set; }

        [Display(Name = "Visible on the storefront")]
        public bool IsActive { get; set; } = true;

        // ---- Display only ----
        public int ProductCount { get; set; }
    }

    public class ProductViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Give the product a name.")]
        [MaxLength(200)]
        [Display(Name = "Product name")]
        public string Name { get; set; } = string.Empty;

        [MaxLength(200)]
        [RegularExpression("^[a-z0-9-]*$",
            ErrorMessage = "Use lowercase letters, numbers and hyphens only.")]
        [Display(Name = "URL slug")]
        public string? Slug { get; set; }

        [Display(Name = "Category")]
        public int? CategoryId { get; set; }

        [MaxLength(300)]
        [Display(Name = "Short description")]
        public string? ShortDescription { get; set; }

        [Display(Name = "Full description")]
        public string? Description { get; set; }

        [MaxLength(60)]
        [Display(Name = "SKU")]
        public string? Sku { get; set; }

        [Required]
        [Range(0.01, 10000000, ErrorMessage = "Enter a price greater than zero.")]
        [Display(Name = "Price (KSh)")]
        public decimal Price { get; set; }

        [Range(0, 10000000)]
        [Display(Name = "Compare-at price (KSh)")]
        public decimal? CompareAtPrice { get; set; }

        [Display(Name = "Track stock levels")]
        public bool TrackStock { get; set; } = true;

        [Range(0, 1000000)]
        [Display(Name = "Stock quantity")]
        public int StockQuantity { get; set; }

        [Display(Name = "Allow ordering when out of stock")]
        public bool AllowBackorder { get; set; }

        [Display(Name = "Visible on the storefront")]
        public bool IsActive { get; set; } = true;

        [Display(Name = "Feature on the shop home page")]
        public bool IsFeatured { get; set; }

        [Range(0, 10000)]
        [Display(Name = "Weight (kg)")]
        public decimal? WeightKg { get; set; }

        // ---- Display only ----
        public List<Trustline.Shop.Models.Category>? AvailableCategories { get; set; }
        public List<Trustline.Shop.Models.ProductImage>? Images { get; set; }
    }
}
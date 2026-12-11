using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Shop.Models
{
    /// <summary>
    /// A product category.
    ///
    /// WHY THIS LIVES IN A SHARED LIBRARY:
    /// Two applications read and write these tables - TrustlineApp for admin,
    /// TrustlineWeb for the storefront. If each defined its own copy of this
    /// class they would drift, and a column rename in one would break the
    /// other at runtime rather than at compile time. One definition, both
    /// projects reference it.
    ///
    /// NOTE the absence of a Company navigation property. Company lives in
    /// TrustlineApp's own DbContext, which this library knows nothing about -
    /// so CompanyId is carried as a plain value and joined manually in the
    /// one or two places a company name is actually needed. That keeps these
    /// entities self-contained, which is what makes sharing them possible.
    /// </summary>
    public class Category
    {
        public int Id { get; set; }

        /// <summary>
        /// Present from the outset even though only Trustline sells at first.
        /// Retrofitting tenancy onto an ecommerce schema means changing every
        /// query, foreign key and uniqueness constraint - carrying an unused
        /// column now costs nothing by comparison.
        /// </summary>
        public int CompanyId { get; set; }

        [Required, MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// URL segment, e.g. "network-security". Stored rather than derived
        /// from the name at render time, because renaming a category after
        /// links exist would otherwise silently break every one of them.
        /// </summary>
        [Required, MaxLength(150)]
        public string Slug { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Description { get; set; }

        /// <summary>Manual ordering, so the storefront is not stuck alphabetical.</summary>
        public int SortOrder { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public ICollection<Product> Products { get; set; } = new List<Product>();
    }
}
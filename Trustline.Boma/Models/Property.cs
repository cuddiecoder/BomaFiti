using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Boma.Models
{
    public enum PropertyKind { Apartment, Estate, Commercial, Villa, Hotel, Other }
    public enum PropertyLifecycleStatus { Pending, Active, Dormant }
    public enum PropertyPurpose { LongTermRental, ShortStay, MixedUse, OwnerOccupied, Other }

    public class Property
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(300)]
        public string? Address { get; set; }

        [MaxLength(100)]
        public string? County { get; set; }

        [MaxLength(100)]
        public string? Town { get; set; }

        [MaxLength(100), RegularExpression("^(Apartment|Estate|Commercial|Villa|Hotel|Other)?$")]
        public string? PropertyType { get; set; }

        [MaxLength(100), RegularExpression("^(LongTermRental|ShortStay|MixedUse|OwnerOccupied|Other)?$")]
        public string? Purpose { get; set; }

        public PropertyLifecycleStatus LifecycleStatus { get; set; } = PropertyLifecycleStatus.Active;

        public double? Latitude { get; set; }

        public double? Longitude { get; set; }

        public bool IsActive { get; set; } = true;

        [MaxLength(30)]
        public string? HelpPhone { get; set; }

        [MaxLength(500)]
        public string? PaymentInstructions { get; set; }

        /// <summary>Safaricom PayBill shortcode that sends C2B confirmations to this app.</summary>
        [MaxLength(20)]
        [System.ComponentModel.DataAnnotations.RegularExpression(@"^\d{5,20}$", ErrorMessage = "Enter a valid numeric PayBill shortcode.")]
        public string? MpesaPaybill { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        [MaxLength(450)]
        public string? CreatedByUserId { get; set; }

        [MaxLength(200)]
        public string? CreatedByName { get; set; }

        public ICollection<Unit> Units { get; set; } = new List<Unit>();
        public ICollection<PropertyBlock> Blocks { get; set; } = new List<PropertyBlock>();
        public ICollection<PropertyImage> Images { get; set; } = new List<PropertyImage>();
    }

    public sealed class PropertyBlock
    {
        public int Id { get; set; }
        public int PropertyId { get; set; }
        public Property Property { get; set; } = null!;
        [Required, MaxLength(100)] public string Name { get; set; } = string.Empty;
        [MaxLength(500)] public string? Description { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public ICollection<Unit> Units { get; set; } = new List<Unit>();
    }

    public sealed class PropertyImage
    {
        public int Id { get; set; }
        public int PropertyId { get; set; }
        public Property Property { get; set; } = null!;
        [Required, MaxLength(260)] public string StorageKey { get; set; } = string.Empty;
        [Required, MaxLength(100)] public string ContentType { get; set; } = string.Empty;
        [MaxLength(160)] public string? Caption { get; set; }
        public long Length { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        [MaxLength(450)] public string? CreatedByUserId { get; set; }
    }
}

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Boma.Models
{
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
    }
}

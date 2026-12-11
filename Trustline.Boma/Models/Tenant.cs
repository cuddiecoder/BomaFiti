using System.ComponentModel.DataAnnotations;

namespace Trustline.Boma.Models
{
    public class Tenant
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(20)]
        public string? Phone { get; set; }

        [MaxLength(200)]
        public string? Email { get; set; }

        [MaxLength(50)]
        public string? NationalId { get; set; }

        [MaxLength(200)]
        public string? EmergencyContact { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        [MaxLength(450)]
        public string? CreatedByUserId { get; set; }

        [MaxLength(200)]
        public string? CreatedByName { get; set; }
    }
}

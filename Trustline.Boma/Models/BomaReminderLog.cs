using System;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Boma.Models
{
    public sealed class BomaReminderLog
    {
        public long Id { get; set; }
        public int CompanyId { get; set; }
        public int PropertyId { get; set; }
        public int UnitTypeId { get; set; }
        public int? TenantId { get; set; }
        [MaxLength(30)] public string? RecipientPhone { get; set; }
        [Required, MaxLength(2000)] public string Message { get; set; } = string.Empty;
        [MaxLength(30)] public string Status { get; set; } = "Pending";
        [MaxLength(100)] public string? ProviderReference { get; set; }
        [MaxLength(450)] public string? SentByUserId { get; set; }
        public DateTime SentAtUtc { get; set; } = DateTime.UtcNow;
    }
}

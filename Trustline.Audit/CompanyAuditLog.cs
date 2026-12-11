using System.ComponentModel.DataAnnotations;

namespace Trustline.Audit;

public sealed class CompanyAuditLog
{
    public long Id { get; set; }
    public int CompanyId { get; set; }

    [MaxLength(450)]
    public string? ActorUserId { get; set; }

    [Required, MaxLength(200)]
    public string ActorName { get; set; } = "System";

    [Required, MaxLength(20)]
    public string Action { get; set; } = string.Empty;

    [Required, MaxLength(120)]
    public string EntityType { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? RecordLabel { get; set; }

    [MaxLength(200)]
    public string? RecordId { get; set; }

    [MaxLength(8000)]
    public string? ChangesJson { get; set; }

    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
}

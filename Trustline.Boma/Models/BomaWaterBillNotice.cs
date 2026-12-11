using System;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Boma.Models;

public class BomaWaterBillNotice
{
    public int Id { get; set; }
    public int WaterBillId { get; set; }
    public WaterBill WaterBill { get; set; } = null!;
    public BomaNoticeChannel Channel { get; set; }
    [MaxLength(200)] public string? Recipient { get; set; }
    public BomaNoticeStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTime? SentAtUtc { get; set; }
    [MaxLength(500)] public string? Error { get; set; }
    [MaxLength(100)] public string? ProviderReference { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

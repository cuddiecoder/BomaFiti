using System;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Boma.Models;

/// <summary>Delivery history for a posted-payment receipt, unique per payment and channel.</summary>
public class BomaPaymentReceiptNotice
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int PaymentId { get; set; }
    public Payment Payment { get; set; } = null!;
    public BomaNoticeChannel Channel { get; set; }
    [MaxLength(200)] public string? Recipient { get; set; }
    public BomaNoticeStatus Status { get; set; } = BomaNoticeStatus.Pending;
    public int Attempts { get; set; }
    public DateTime? SentAtUtc { get; set; }
    [MaxLength(500)] public string? Error { get; set; }
    [MaxLength(100)] public string? ProviderReference { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

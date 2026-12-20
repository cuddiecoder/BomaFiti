using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models;

public enum MaintenanceStatus { Submitted, Assigned, InProgress, Waiting, Completed, Cancelled }
public enum MaintenancePriority { Low, Normal, Urgent }
public enum PropertyExpenseStatus { Draft, PendingApproval, Approved, Rejected, Paid }

public sealed class MaintenanceRequest
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int PropertyId { get; set; }
    public Property Property { get; set; } = null!;
    public int? UnitId { get; set; }
    public Unit? Unit { get; set; }
    [Required, MaxLength(160)] public string Title { get; set; } = string.Empty;
    [Required, MaxLength(3000)] public string Description { get; set; } = string.Empty;
    public MaintenancePriority Priority { get; set; } = MaintenancePriority.Normal;
    public MaintenanceStatus Status { get; set; } = MaintenanceStatus.Submitted;
    [MaxLength(450)] public string? AssignedToUserId { get; set; }
    [MaxLength(150)] public string? AssignedToName { get; set; }
    [Column(TypeName = "decimal(12,2)")] public decimal? EstimatedCost { get; set; }
    [Column(TypeName = "decimal(12,2)")] public decimal? FinalCost { get; set; }
    [MaxLength(450)] public string? CreatedByUserId { get; set; }
    [MaxLength(150)] public string? CreatedByName { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
}

public sealed class PropertyExpense
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int PropertyId { get; set; }
    public Property Property { get; set; } = null!;
    public int? BlockId { get; set; }
    public PropertyBlock? Block { get; set; }
    [MaxLength(50)] public string? Category { get; set; }
    [MaxLength(150)] public string? Supplier { get; set; }
    [Required, MaxLength(300)] public string Description { get; set; } = string.Empty;
    [Column(TypeName = "decimal(12,2)")] public decimal Amount { get; set; }
    public DateTime ExpenseDate { get; set; }
    public PropertyExpenseStatus Status { get; set; } = PropertyExpenseStatus.PendingApproval;
    [MaxLength(450)] public string? CreatedByUserId { get; set; }
    [MaxLength(150)] public string? CreatedByName { get; set; }
    [MaxLength(450)] public string? ReviewedByUserId { get; set; }
    [MaxLength(150)] public string? ReviewedByName { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAtUtc { get; set; }
    public DateTime? PaidAtUtc { get; set; }
}

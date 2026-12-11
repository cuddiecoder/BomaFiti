using System;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    /// <summary>
    /// One row per save that changed someone's permissions: who was changed,
    /// who changed them, and a plain-language summary of what moved.
    /// Append-only, like the unit ledger - history is never edited.
    /// </summary>
    public class PermissionChangeLog
    {
        public int Id { get; set; }

        [Required, MaxLength(450)]
        public string TargetUserId { get; set; } = string.Empty;

        [MaxLength(450)]
        public string? ChangedByUserId { get; set; }

        public int? CompanyId { get; set; }

        [Required, MaxLength(4000)]
        public string Summary { get; set; } = string.Empty;

        public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
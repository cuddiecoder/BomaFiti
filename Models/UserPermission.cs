using System;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    /// <summary>
    /// One grant: what one user may do in one area of one module.
    ///
    /// ModuleKey and AreaKey are strings that match PermissionCatalogue, not
    /// foreign keys. The catalogue lives in code, so a new area needs no
    /// migration - only a new row when someone ticks it.
    /// </summary>
    public class UserPermission
    {
        public int Id { get; set; }

        [Required, MaxLength(450)]
        public string UserId { get; set; } = string.Empty;

        [Required, MaxLength(40)]
        public string ModuleKey { get; set; } = string.Empty;

        [Required, MaxLength(40)]
        public string AreaKey { get; set; } = string.Empty;

        public bool CanRead { get; set; }
        public bool CanWrite { get; set; }

        [MaxLength(450)]
        public string? UpdatedByUserId { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
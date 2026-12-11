using System;

namespace BomaFiti.Models
{
    /// <summary>
    /// Grants ONE specific user access to ONE specific module — the
    /// per-user layer on top of Company-level access. An Owner
    /// doesn't need rows here (they see everything their company has
    /// ticked automatically); this table only matters for Staff
    /// accounts, and can never grant a module the company itself
    /// hasn't enabled (enforced in code, not just at the DB level).
    /// </summary>
    public class UserModuleAccess
    {
        public string UserId { get; set; } = string.Empty;
        public ApplicationUser User { get; set; } = null!;

        public int ModuleId { get; set; }
        public AppModule Module { get; set; } = null!;

        public DateTime GrantedAtUtc { get; set; } = DateTime.UtcNow;
    }
}

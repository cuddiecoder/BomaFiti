using System;

namespace BomaFiti.Models
{
    public class ImpersonationLog
    {
        public int Id { get; set; }

        public string SuperAdminUserId { get; set; } = string.Empty;
        public ApplicationUser SuperAdminUser { get; set; } = null!;

        public int CompanyId { get; set; }
        public Company Company { get; set; } = null!;

        public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? EndedAtUtc { get; set; }
    }
}
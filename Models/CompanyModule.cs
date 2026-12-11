using System;

namespace BomaFiti.Models
{
    public class CompanyModule
    {
        public int CompanyId { get; set; }
        public Company Company { get; set; } = null!;

        public int ModuleId { get; set; }
        public AppModule Module { get; set; } = null!;

        public DateTime EnabledAtUtc { get; set; } = DateTime.UtcNow;
    }
}
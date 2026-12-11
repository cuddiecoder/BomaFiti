using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public class Company
    {
        public int Id { get; set; }

        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        public string Slug { get; set; } = string.Empty; // internal identifier, e.g. "acmecorp"

        public string? LogoUrl { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public ICollection<CompanyModule> CompanyModules { get; set; } = new List<CompanyModule>();
        public ICollection<ApplicationUser> Users { get; set; } = new List<ApplicationUser>();
        public CompanySubscription? Subscription { get; set; }
    }
}

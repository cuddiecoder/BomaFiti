using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public enum CompanyAccountStatus
    {
        Active = 1,
        Suspended = 2,
        Unsubscribed = 3
    }

    public class Company
    {
        public int Id { get; set; }

        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        public string Slug { get; set; } = string.Empty; // internal identifier, e.g. "acmecorp"

        [MaxLength(500)]
        public string? Address { get; set; }

        public string? LogoUrl { get; set; }

        public bool IsActive { get; set; } = true;

        public CompanyAccountStatus AccountStatus { get; set; } = CompanyAccountStatus.Active;

        [MaxLength(1000)]
        public string? AccountStatusReason { get; set; }

        public DateTime? AccountStatusChangedAtUtc { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public ICollection<CompanyModule> CompanyModules { get; set; } = new List<CompanyModule>();
        public ICollection<ApplicationUser> Users { get; set; } = new List<ApplicationUser>();
        public CompanySubscription? Subscription { get; set; }
    }
}

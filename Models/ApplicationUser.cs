using Microsoft.AspNetCore.Identity;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public class ApplicationUser : IdentityUser
    {
        public string FullName { get; set; } = string.Empty;

        [MaxLength(100)]
        public string? JobTitle { get; set; }

        // Null for platform administrators and renter accounts.
        public int? CompanyId { get; set; }
        public Company? Company { get; set; }

        // Renter accounts are linked to one renter record; owner and staff
        // accounts use CompanyId and leave this unset.
        public int? TenantId { get; set; }
    }
}

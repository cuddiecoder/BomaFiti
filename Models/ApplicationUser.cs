using Microsoft.AspNetCore.Identity;

namespace BomaFiti.Models
{
    public class ApplicationUser : IdentityUser
    {
        public string FullName { get; set; } = string.Empty;

        // Null for platform administrators and renter accounts.
        public int? CompanyId { get; set; }
        public Company? Company { get; set; }

        // Renter accounts are linked to one renter record; owner and staff
        // accounts use CompanyId and leave this unset.
        public int? TenantId { get; set; }
    }
}

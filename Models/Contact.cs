using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    /// <summary>
    /// One entry in a company's address book.
    ///
    /// Distinct from ApplicationUser deliberately: a contact is someone a
    /// company SENDS TO, whereas a user is someone who SIGNS IN. A customer
    /// receiving bill reminders should never need a platform account, and a
    /// staff member with a login is reachable through a dynamic group without
    /// being duplicated here.
    /// </summary>
    public class Contact
    {
        public int Id { get; set; }

        /// <summary>
        /// Tenant scope. Every query must filter on this - an address book
        /// leaking between companies would expose one client's customer list
        /// to another.
        /// </summary>
        public int CompanyId { get; set; }
        public Company Company { get; set; } = null!;

        [Required, MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Stored NORMALISED (254XXXXXXXXX), never as typed.
        ///
        /// Normalising on the way in is what makes the uniqueness constraint
        /// meaningful: without it, 0712345678 and +254712345678 would be two
        /// different rows for one person, and a bulk send would bill twice to
        /// deliver twice to the same handset.
        /// </summary>
        [Required, MaxLength(20)]
        public string Mobile { get; set; } = string.Empty;

        [MaxLength(200)]
        public string? Email { get; set; }

        [MaxLength(500)]
        public string? Notes { get; set; }

        /// <summary>
        /// Soft delete. Contacts are deactivated rather than removed so that
        /// historical campaigns still make sense - a deleted row would leave
        /// past sends referencing a recipient nobody can identify.
        /// </summary>
        public bool IsActive { get; set; } = true;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public ICollection<ContactGroupMember> GroupMemberships { get; set; } = new List<ContactGroupMember>();
    }
}
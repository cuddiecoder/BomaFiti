using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    /// <summary>
    /// A named, manually-curated list of contacts.
    ///
    /// STATIC vs DYNAMIC:
    /// This models a STATIC group - membership is an explicit stored list,
    /// changed only when someone edits it. Dynamic groups (all users, users
    /// with a given module, admins) are NOT stored here; they are resolved by
    /// query at send time, so a new hire is included automatically without
    /// anyone maintaining a list.
    ///
    /// Keeping the two separate matters: storing dynamic membership would
    /// mean it silently going stale, and querying static membership is
    /// impossible since there is no rule to query by.
    /// </summary>
    public class ContactGroup
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }
        public Company Company { get; set; } = null!;

        [Required, MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Description { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public ICollection<ContactGroupMember> Members { get; set; } = new List<ContactGroupMember>();
    }

    /// <summary>
    /// Join table for the many-to-many between contacts and groups.
    ///
    /// Many-to-many rather than one-group-per-contact because the same person
    /// is legitimately in several lists - an employee who is also a customer.
    /// Storing them once and linking means updating their number fixes it
    /// everywhere, rather than leaving stale copies behind.
    /// </summary>
    public class ContactGroupMember
    {
        public int ContactId { get; set; }
        public Contact Contact { get; set; } = null!;

        public int ContactGroupId { get; set; }
        public ContactGroup ContactGroup { get; set; } = null!;

        public DateTime AddedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
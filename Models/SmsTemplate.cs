using System;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    /// <summary>
    /// A saved message body a company can reuse.
    ///
    /// Scoped per company rather than shared platform-wide: a water utility's
    /// bill reminder is not useful to a different client, and one tenant
    /// seeing another's message wording would leak commercial detail.
    ///
    /// Templates may contain __Placeholder__ tokens. Those only resolve in
    /// Custom SMS, where a spreadsheet supplies the values - used in a plain
    /// bulk send they would go out literally. The UI warns about this rather
    /// than blocking it, since a template can legitimately be written for
    /// custom sends and simply picked in the wrong place.
    /// </summary>
    public class SmsTemplate
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }
        public Company Company { get; set; } = null!;

        [Required, MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        [Required]
        public string Body { get; set; } = string.Empty;

        /// <summary>
        /// Who created it. Kept for audit rather than access control - any
        /// member of the company can use any of its templates.
        /// </summary>
        [MaxLength(450)]
        public string? CreatedByUserId { get; set; }

        /// <summary>
        /// Incremented each time the template is used for a send. Lets the
        /// list surface what is actually working rather than ordering
        /// everything alphabetically forever.
        /// </summary>
        public int TimesUsed { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? LastUsedAtUtc { get; set; }
    }
}
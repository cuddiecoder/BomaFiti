using System;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Shop.Models
{
    public enum DocumentType
    {
        Quotation = 1,
        Invoice = 2,
        DeliveryNote = 3,
        Receipt = 4
    }

    /// <summary>
    /// The next sequence number for one document type, in one year, for one
    /// company.
    ///
    /// WHY A COUNTER TABLE rather than SELECT MAX(number) + 1:
    /// Two people issuing invoices at the same moment would both read the same
    /// maximum and both write the same number. Financial documents cannot
    /// share numbers - it makes reconciliation impossible and, for tax
    /// documents, is a compliance problem rather than an inconvenience.
    ///
    /// A row per (company, type, year) that is locked and incremented inside a
    /// transaction gives numbers that are unique and gap-free even under
    /// concurrent use. The database does the arbitration, which is the only
    /// place it can be done reliably.
    ///
    /// Reset per year by design, so numbering reads QUO-2026-0001 and starts
    /// again at 0001 each January - which is what most accountants expect and
    /// keeps the sequence readable rather than climbing forever.
    /// </summary>
    public class DocumentCounter
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        public DocumentType Type { get; set; }

        public int Year { get; set; }

        /// <summary>The last number issued. The next document takes this plus one.</summary>
        public int LastNumber { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
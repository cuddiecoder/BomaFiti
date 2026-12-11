using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Trustline.Boma.Models
{
    public class ChargeType
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        [Required, MaxLength(100)]
        public string Name { get; set; } = string.Empty; // e.g. "Garbage Collection", "Parking"

        /// <summary>Mandatory types can be assigned as recurring charges; optional types are added to invoices as needed.</summary>
        public bool IsMandatory { get; set; } = true;

        public ICollection<ChargeTypeAssignment> Assignments { get; set; } = new List<ChargeTypeAssignment>();
    }
}

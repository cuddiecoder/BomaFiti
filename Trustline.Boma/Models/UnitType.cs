using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Trustline.Boma.Models
{
    public class UnitType
    {
        public int Id { get; set; }

        public int CompanyId { get; set; }

        [Required, MaxLength(100)]
        public string Name { get; set; } = string.Empty; // e.g. "Bedsitter", "1 Bedroom"

        [Column(TypeName = "decimal(12,2)")]
        public decimal DefaultRent { get; set; }

        public ICollection<Unit> Units { get; set; } = new List<Unit>();
    }
}
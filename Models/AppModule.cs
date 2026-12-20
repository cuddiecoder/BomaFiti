using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public class AppModule
    {
        public int Id { get; set; }

        [Required, MaxLength(50)]
        public string Key { get; set; } = string.Empty; // "boma" for the core property-management area

        [Required, MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        public string? Description { get; set; }

        public ICollection<CompanyModule> CompanyModules { get; set; } = new List<CompanyModule>();
    }
}

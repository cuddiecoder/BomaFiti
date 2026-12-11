using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models
{
    public class AppModule
    {
        public int Id { get; set; }

        [Required, MaxLength(50)]
        public string Key { get; set; } = string.Empty; // "erp", "communications", "ids", "cyber-academy"

        [Required, MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        public string? Description { get; set; }

        public ICollection<CompanyModule> CompanyModules { get; set; } = new List<CompanyModule>();
    }
}
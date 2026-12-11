using System.Collections.Generic;

namespace BomaFiti.Models
{
    public class EditCompanyModulesViewModel
    {
        public int CompanyId { get; set; }
        public string CompanyName { get; set; } = string.Empty;
        public List<AppModule> AllModules { get; set; } = new();
        public List<int> SelectedModuleIds { get; set; } = new();
    }
}
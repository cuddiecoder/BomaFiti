using System.Collections.Generic;

namespace BomaFiti.Models
{
    public class ManageAccessViewModel
    {
        public string UserId { get; set; } = string.Empty;
        public string UserFullName { get; set; } = string.Empty;
        public List<int> SelectedModuleIds { get; set; } = new();
        public List<AppModule> AvailableModules { get; set; } = new();
        /// <summary>Ticked boxes from the permission matrix, as "module:area:read" / "module:area:write".</summary>
        public List<string> Grants { get; set; } = new();
    }
}
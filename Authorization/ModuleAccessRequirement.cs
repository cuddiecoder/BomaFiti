using Microsoft.AspNetCore.Authorization;

namespace BomaFiti.Authorization
{
    /// <summary>
    /// Marks an [Authorize] policy as requiring access to a specific
    /// module, identified by its Key (e.g. "communications", "erp").
    /// Attach via [Authorize(Policy = "ModuleAccess:communications")] —
    /// see ModuleAccessPolicyProvider for how that string gets turned
    /// into one of these at runtime.
    /// </summary>
    public class ModuleAccessRequirement : IAuthorizationRequirement
    {
        public string ModuleKey { get; }

        public ModuleAccessRequirement(string moduleKey)
        {
            ModuleKey = moduleKey;
        }
    }
}
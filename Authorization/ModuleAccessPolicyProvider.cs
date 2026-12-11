using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using System;
using System.Threading.Tasks;

namespace BomaFiti.Authorization
{
    /// <summary>
    /// Lets controllers write [Authorize(Policy = "ModuleAccess:erp")] for a
    /// whole module, or [Authorize(Policy = "AreaAccess:communications:outbox")]
    /// for one area (optionally ":read" or ":write" to force a level),
    /// without registering a named policy for each one.
    ///
    /// A malformed or unknown area returns no policy, which makes ASP.NET
    /// throw on first use. That is deliberate: a typo should fail loudly
    /// while testing, not silently lock everyone out or let everyone in.
    /// </summary>
    public class ModuleAccessPolicyProvider : IAuthorizationPolicyProvider
    {
        private const string ModulePrefix = "ModuleAccess:";
        private const string AreaPrefix = "AreaAccess:";
        private readonly DefaultAuthorizationPolicyProvider _fallback;

        public ModuleAccessPolicyProvider(IOptions<AuthorizationOptions> options)
        {
            _fallback = new DefaultAuthorizationPolicyProvider(options);
        }

        public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => _fallback.GetDefaultPolicyAsync();
        public Task<AuthorizationPolicy?> GetFallbackPolicyAsync() => _fallback.GetFallbackPolicyAsync();

        public Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
        {
            if (policyName.StartsWith(ModulePrefix, StringComparison.OrdinalIgnoreCase))
            {
                var moduleKey = policyName.Substring(ModulePrefix.Length);
                var policy = new AuthorizationPolicyBuilder()
                    .AddRequirements(new ModuleAccessRequirement(moduleKey))
                    .Build();
                return Task.FromResult<AuthorizationPolicy?>(policy);
            }

            if (policyName.StartsWith(AreaPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(BuildAreaPolicy(policyName.Substring(AreaPrefix.Length)));
            }

            return _fallback.GetPolicyAsync(policyName);
        }

        private static AuthorizationPolicy? BuildAreaPolicy(string spec)
        {
            var parts = spec.Split(':');
            if (parts.Length < 2 || parts.Length > 3) return null;

            var moduleKey = parts[0];
            var areaKey = parts[1];

            if (PermissionCatalogue.FindArea(moduleKey, areaKey) == null) return null;

            AccessLevels? level = null;

            if (parts.Length == 3)
            {
                if (parts[2].Equals("read", StringComparison.OrdinalIgnoreCase)) level = AccessLevels.Read;
                else if (parts[2].Equals("write", StringComparison.OrdinalIgnoreCase)) level = AccessLevels.Write;
                else return null;
            }

            return new AuthorizationPolicyBuilder()
                .AddRequirements(new AreaAccessRequirement(moduleKey, areaKey, level))
                .Build();
        }
    }
}
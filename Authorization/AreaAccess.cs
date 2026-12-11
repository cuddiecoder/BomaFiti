using Microsoft.AspNetCore.Authorization;
using System.Threading.Tasks;

namespace BomaFiti.Authorization
{
    public class AreaAccessRequirement : IAuthorizationRequirement
    {
        public AreaAccessRequirement(string moduleKey, string areaKey, AccessLevels? explicitLevel)
        {
            ModuleKey = moduleKey;
            AreaKey = areaKey;
            ExplicitLevel = explicitLevel;
        }

        public string ModuleKey { get; }
        public string AreaKey { get; }

        /// <summary>Null means "infer from the HTTP method".</summary>
        public AccessLevels? ExplicitLevel { get; }
    }

    /// <summary>
    /// Applies [Authorize(Policy = "AreaAccess:communications:outbox")].
    ///
    /// The level is inferred from the request: GET, HEAD and OPTIONS need
    /// Read; anything else needs Write. This codebase uses POST for every
    /// mutation, so one attribute per controller gives the right split
    /// without decorating every action.
    /// </summary>
    public class AreaAccessHandler : AuthorizationHandler<AreaAccessRequirement>
    {
        private readonly IPermissionService _permissions;
        private readonly IHttpContextAccessor _http;

        public AreaAccessHandler(IPermissionService permissions, IHttpContextAccessor http)
        {
            _permissions = permissions;
            _http = http;
        }

        protected override async Task HandleRequirementAsync(
            AuthorizationHandlerContext context, AreaAccessRequirement requirement)
        {
            var level = requirement.ExplicitLevel ?? LevelFor(_http.HttpContext?.Request.Method);

            if (await _permissions.HasAccessAsync(
                    context.User, requirement.ModuleKey, requirement.AreaKey, level))
            {
                context.Succeed(requirement);
            }
        }

        // No method known means Write, the stricter answer.
        private static AccessLevels LevelFor(string? method) =>
            method != null && (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
                ? AccessLevels.Read
                : AccessLevels.Write;
    }
}
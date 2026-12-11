using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using System.Threading.Tasks;
using BomaFiti.Models;

namespace BomaFiti.Services
{
    public class CurrentCompanyContext : ICurrentCompanyContext
    {
        public const string SessionKey = "ActingAsCompanyId";

        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly UserManager<ApplicationUser> _userManager;

        public CurrentCompanyContext(IHttpContextAccessor httpContextAccessor, UserManager<ApplicationUser> userManager)
        {
            _httpContextAccessor = httpContextAccessor;
            _userManager = userManager;
        }

        public Task<bool> IsActingAsAsync()
        {
            var session = _httpContextAccessor.HttpContext?.Session;
            var value = session?.GetInt32(SessionKey);
            return Task.FromResult(value != null);
        }

        public async Task<int?> GetEffectiveCompanyIdAsync()
        {
            var context = _httpContextAccessor.HttpContext;
            if (context == null) return null;

            // Platform staff - SuperAdmin and PlatformAdmin alike - may act as
            // a company. The session value is only ever set by
            // SupportAccessController, which only platform roles can reach,
            // and it is honoured here only for those roles, so a company user
            // can never inherit someone else's acting-as state.
            if (context.User.IsInRole(AppRoles.SuperAdmin) || context.User.IsInRole(AppRoles.PlatformAdmin))
            {
                var actingAs = context.Session.GetInt32(SessionKey);
                if (actingAs != null)
                {
                    context.Items["BomaFiti.EffectiveCompanyId"] = actingAs.Value;
                    return actingAs;
                }
            }

            var user = await _userManager.GetUserAsync(context.User);
            if (user?.CompanyId is int companyId)
                context.Items["BomaFiti.EffectiveCompanyId"] = companyId;
            return user?.CompanyId;
        }
    }
}

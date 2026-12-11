using Microsoft.AspNetCore.Http;

namespace Trustline.Audit;

public sealed record AuditIdentity(int? CompanyId, string? UserId, string DisplayName);

public interface IAuditIdentityProvider
{
    AuditIdentity? GetCurrent();
}

public sealed class HttpAuditIdentityProvider(Microsoft.AspNetCore.Http.IHttpContextAccessor accessor)
    : IAuditIdentityProvider
{
    public AuditIdentity? GetCurrent()
    {
        var context = accessor.HttpContext;
        if (context == null) return null;

        int? companyId = null;
        if (context.Items.TryGetValue("Trustline.EffectiveCompanyId", out var cached)
            && cached is int cachedId)
            companyId = cachedId;

        var user = context.User;
        var userId = user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var displayName = user.FindFirst(System.Security.Claims.ClaimTypes.GivenName)?.Value;
        if (string.IsNullOrWhiteSpace(displayName)) displayName = user.Identity?.Name;
        if (string.IsNullOrWhiteSpace(displayName)) displayName = "System";

        return new AuditIdentity(companyId, userId, displayName);
    }
}

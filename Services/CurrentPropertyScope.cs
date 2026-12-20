using BomaFiti.Models;
using BomaFiti.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Trustline.Boma.Data;

namespace BomaFiti.Services;

public sealed record PropertyScopeOption(int Id, string Name);

public interface ICurrentPropertyScope : IPropertyAccessScope
{
    IReadOnlyList<PropertyScopeOption> Properties { get; }
    int? SelectedPropertyId { get; }
    string? SelectedPropertyName { get; }
    void Set(IReadOnlyList<PropertyScopeOption> properties, int[] effectiveIds, bool restricted, int? selectedPropertyId);
}

public sealed class CurrentPropertyScope : ICurrentPropertyScope
{
    public bool IsRestricted { get; private set; }
    public int[] PropertyIds { get; private set; } = Array.Empty<int>();
    public IReadOnlyList<PropertyScopeOption> Properties { get; private set; } = Array.Empty<PropertyScopeOption>();
    public int? SelectedPropertyId { get; private set; }
    public string? SelectedPropertyName => Properties.FirstOrDefault(p => p.Id == SelectedPropertyId)?.Name;

    public void Set(IReadOnlyList<PropertyScopeOption> properties, int[] effectiveIds, bool restricted, int? selectedPropertyId)
    {
        Properties = properties;
        PropertyIds = effectiveIds;
        IsRestricted = restricted;
        SelectedPropertyId = selectedPropertyId;
    }
}

public sealed class PropertyScopeMiddleware(RequestDelegate next)
{
    public const string SessionKey = "BomaFiti.SelectedPropertyId";

    public async Task InvokeAsync(HttpContext context, UserManager<ApplicationUser> userManager,
        Trustline.Boma.Data.BomaDbContext bomaDb, BomaPlatformDbContext platformDb,
        SignInManager<ApplicationUser> signInManager, ICurrentPropertyScope propertyScope)
    {
        var user = context.User.Identity?.IsAuthenticated == true
            ? await userManager.GetUserAsync(context.User)
            : null;
        if (user?.CompanyId is int accountCompanyId
            && !context.User.IsInRole(AppRoles.SuperAdmin)
            && !context.User.IsInRole(AppRoles.PlatformAdmin))
        {
            var companyActive = await platformDb.Companies.AsNoTracking()
                .AnyAsync(c => c.Id == accountCompanyId && c.IsActive && c.AccountStatus == CompanyAccountStatus.Active);
            if (!companyActive)
            {
                await signInManager.SignOutAsync();
                context.Response.Redirect("/Account/Login?companyInactive=true");
                return;
            }
        }
        if (user?.CompanyId is int companyId && user.TenantId == null
            && !context.User.IsInRole(AppRoles.SuperAdmin) && !context.User.IsInRole(AppRoles.PlatformAdmin))
        {
            var properties = await bomaDb.Properties.AsNoTracking()
                .Where(p => p.CompanyId == companyId)
                .OrderBy(p => p.Name)
                .Select(p => new PropertyScopeOption(p.Id, p.Name))
                .ToListAsync();
            var propertyIds = properties.Select(p => p.Id).ToArray();
            var grants = context.User.IsInRole(AppRoles.Owner)
                ? Array.Empty<int>()
                : await bomaDb.UserPropertyAccess.AsNoTracking()
                    .Where(a => a.UserId == user.Id)
                    .Select(a => a.PropertyId)
                    .ToArrayAsync();
            var hasFullAccess = context.User.IsInRole(AppRoles.Owner) || grants.Length == 0 || grants.Contains(0);
            var assignedIds = grants.Where(id => id != 0 && propertyIds.Contains(id)).ToArray();
            var allowed = hasFullAccess
                ? propertyIds
                : assignedIds;

            int? selected = context.Session.GetInt32(SessionKey);
            if (selected.HasValue && !allowed.Contains(selected.Value))
            {
                context.Session.Remove(SessionKey);
                selected = null;
            }
            var effectiveIds = selected.HasValue ? new[] { selected.Value } : allowed;
            // A saved grant list restricts staff. No grant rows means legacy or explicitly full-property access.
            var restricted = selected.HasValue || (!hasFullAccess);
            propertyScope.Set(properties.Where(p => allowed.Contains(p.Id)).ToList(), effectiveIds, restricted, selected);
        }

        await next(context);
    }
}

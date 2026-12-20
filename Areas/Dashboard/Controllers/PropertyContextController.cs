using BomaFiti.Models;
using BomaFiti.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BomaFiti.Areas.Dashboard.Controllers;

[Area("Dashboard")]
[Authorize(Roles = AppRoles.Owner + "," + AppRoles.Staff)]
public sealed class PropertyContextController(ICurrentPropertyScope propertyScope) : Controller
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Select(int? propertyId, string? returnUrl)
    {
        if (propertyId.HasValue && !propertyScope.Properties.Any(p => p.Id == propertyId.Value))
            return Forbid();

        if (propertyId.HasValue)
            HttpContext.Session.SetInt32(PropertyScopeMiddleware.SessionKey, propertyId.Value);
        else
            HttpContext.Session.Remove(PropertyScopeMiddleware.SessionKey);

        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction("Index", "Overview");
    }
}

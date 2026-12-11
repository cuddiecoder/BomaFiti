using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Services;
using BomaFiti.Models;
using BomaFiti.Services;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Roles = AppRoles.SuperAdmin + "," + AppRoles.Owner)]
    public sealed class DataRetentionController : Controller
    {
        private readonly ICurrentCompanyContext _company;
        private readonly TenantDataRetentionService _retention;
        public DataRetentionController(ICurrentCompanyContext company, TenantDataRetentionService retention)
        { _company = company; _retention = retention; }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Run(CancellationToken ct)
        {
            var companyId = await _company.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var result = await _retention.AnonymizeAsync(companyId.Value, DateTime.UtcNow, ct);
            TempData["StatusMessage"] = $"Anonymized {result.Anonymized} eligible former tenant record(s). Financial records remain unchanged.";
            return RedirectToAction("Index", "BillingSettings");
        }
    }
}

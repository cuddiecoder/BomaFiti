using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using BomaFiti.Services;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:water-rate")]
    public class WaterRateController : Controller
    {
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;

        public WaterRateController(BomaDbContext boma, ICurrentCompanyContext companyContext)
        {
            _boma = boma;
            _companyContext = companyContext;
        }

        public async Task<IActionResult> Index(int? propertyId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var properties = await _boma.Properties.Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.Name).ToListAsync();
            ViewBag.Properties = properties;
            ViewBag.PropertyId = propertyId;
            var history = await _boma.WaterRateSettings
                .Where(w => w.CompanyId == companyId && (propertyId == null ? w.PropertyId == null : w.PropertyId == propertyId))
                .OrderByDescending(w => w.EffectiveFrom)
                .ToListAsync();

            return View(history);
        }

        [HttpGet]
        public async Task<IActionResult> Create(int? propertyId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            ViewBag.Properties = await _boma.Properties.Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.Name).ToListAsync();
            return View(new WaterRateSetting { EffectiveFrom = DateTime.UtcNow.Date, PropertyId = propertyId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(WaterRateSetting model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            model.EffectiveFrom = DateTime.SpecifyKind(model.EffectiveFrom, DateTimeKind.Utc);

            if (model.PropertyId != null && !await _boma.Properties.AnyAsync(p => p.Id == model.PropertyId && p.CompanyId == companyId))
                return NotFound();

            if (await _boma.WaterRateSettings.AnyAsync(w => w.CompanyId == companyId && w.PropertyId == model.PropertyId && w.EffectiveFrom >= model.EffectiveFrom))
                ModelState.AddModelError(nameof(model.EffectiveFrom), "A new rate must start after the existing rate history.");

            if (!ModelState.IsValid)
            {
                ViewBag.Properties = await _boma.Properties.Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.Name).ToListAsync();
                return View(model);
            }

            // Close out whatever rate was previously open-ended, so there is
            // never more than one rate with no EffectiveTo at a time — the
            // new rate's start becomes the old one's end.
            var currentOpenRate = await _boma.WaterRateSettings
                .Where(w => w.CompanyId == companyId && w.PropertyId == model.PropertyId && w.EffectiveTo == null)
                .OrderByDescending(w => w.EffectiveFrom)
                .FirstOrDefaultAsync();

            if (currentOpenRate != null)
            {
                currentOpenRate.EffectiveTo = model.EffectiveFrom;
            }

            model.CompanyId = companyId.Value;
            model.EffectiveTo = null;
            _boma.WaterRateSettings.Add(model);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"New water rate set: KSh {model.RatePerUnit:N2} per unit, effective {model.EffectiveFrom:dd MMM yyyy}.";
            return RedirectToAction(nameof(Index), new { propertyId = model.PropertyId });
        }
    }
}

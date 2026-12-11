using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using BomaFiti.Services;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:unit-types")]
    public class UnitTypesController : Controller
    {
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;

        public UnitTypesController(BomaDbContext boma, ICurrentCompanyContext companyContext)
        {
            _boma = boma;
            _companyContext = companyContext;
        }

        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var types = await _boma.UnitTypes
                .Where(t => t.CompanyId == companyId)
                .OrderBy(t => t.Name)
                .ToListAsync();

            return View(types);
        }

        [HttpGet]
        public IActionResult Create()
        {
            return View(new UnitType());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(UnitType model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            if (!ModelState.IsValid) return View(model);

            model.CompanyId = companyId.Value;
            _boma.UnitTypes.Add(model);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Created '{model.Name}'.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var type = await _boma.UnitTypes
                .FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId);

            if (type == null) return NotFound();

            return View(type);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(UnitType model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var type = await _boma.UnitTypes
                .FirstOrDefaultAsync(t => t.Id == model.Id && t.CompanyId == companyId);

            if (type == null) return NotFound();

            if (!ModelState.IsValid) return View(model);

            type.Name = model.Name;
            type.DefaultRent = model.DefaultRent;

            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Updated '{type.Name}'.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var type = await _boma.UnitTypes
                .FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId);

            if (type == null) return NotFound();

            var inUse = await _boma.Units.AnyAsync(u => u.UnitTypeId == id);
            if (inUse)
            {
                TempData["StatusMessage"] = $"'{type.Name}' is used by existing units and cannot be removed.";
                return RedirectToAction(nameof(Index));
            }

            _boma.UnitTypes.Remove(type);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Removed '{type.Name}'.";
            return RedirectToAction(nameof(Index));
        }
    }
}
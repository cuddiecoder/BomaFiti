using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using BomaFiti.Services;
using BomaFiti.Services.Boma;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:properties")]
    public class UnitsController : Controller
    {
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;

        public UnitsController(BomaDbContext boma, ICurrentCompanyContext companyContext)
        {
            _boma = boma;
            _companyContext = companyContext;
        }

        private async Task<Property?> LoadOwnedPropertyAsync(int propertyId, int companyId) =>
            await _boma.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && p.CompanyId == companyId);

        public async Task<IActionResult> Index(int propertyId, int? unitTypeId, UnitStatus? status)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var property = await LoadOwnedPropertyAsync(propertyId, companyId.Value);
            if (property == null) return NotFound();

            var query = _boma.Units.Where(u => u.PropertyId == propertyId && u.Property.CompanyId == companyId);
            if (unitTypeId != null) query = query.Where(u => u.UnitTypeId == unitTypeId);
            if (status != null) query = query.Where(u => u.Status == status);
            var units = await query
                .Include(u => u.UnitType)
                .OrderBy(u => u.UnitNumber)
                .ToListAsync();

            ViewBag.Property = property;
            ViewBag.UnitTypes = await _boma.UnitTypes.Where(t => t.CompanyId == companyId && _boma.Units.Any(u => u.UnitTypeId == t.Id && u.PropertyId == propertyId)).OrderBy(t => t.Name).ToListAsync();
            return View(units);
        }

        [HttpGet]
        public async Task<IActionResult> ExportCsv(int propertyId, int? unitTypeId, UnitStatus? status, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var property = await LoadOwnedPropertyAsync(propertyId, companyId.Value);
            if (property == null) return NotFound();
            var query = _boma.Units.AsNoTracking()
                .Include(u => u.UnitType)
                .Where(u => u.PropertyId == propertyId && u.Property.CompanyId == companyId);
            if (unitTypeId != null) query = query.Where(u => u.UnitTypeId == unitTypeId);
            if (status != null) query = query.Where(u => u.Status == status);
            var units = await query.OrderBy(u => u.UnitNumber).ToListAsync(ct);
            var leases = await _boma.Leases.AsNoTracking()
                .Include(l => l.Tenant)
                .Where(l => l.Unit.PropertyId == propertyId && l.Unit.Property.CompanyId == companyId && l.IsActive)
                .ToDictionaryAsync(l => l.UnitId, ct);
            var bytes = BomaExcelCsv.Create(
                new[] { "Property", "Unit", "House type", "Status", "Monthly rent", "Tenant", "Tenant phone", "Account reference" },
                units.Select(u =>
                {
                    leases.TryGetValue(u.Id, out var lease);
                    return (IEnumerable<object?>)new object?[] { property.Name, u.UnitNumber, u.UnitType.Name,
                        u.Status.ToString(), u.MonthlyRentOverride ?? u.UnitType.DefaultRent, lease?.Tenant.Name,
                        lease?.Tenant.Phone, u.AccountReference };
                }));
            return File(bytes, "text/csv; charset=utf-8", $"units-{propertyId}-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        [HttpGet]
        public async Task<IActionResult> Create(int propertyId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var property = await LoadOwnedPropertyAsync(propertyId, companyId.Value);
            if (property == null) return NotFound();

            ViewBag.Property = property;
            ViewBag.UnitTypes = await _boma.UnitTypes
                .Where(t => t.CompanyId == companyId)
                .OrderBy(t => t.Name)
                .ToListAsync();
            ViewBag.Blocks = await _boma.PropertyBlocks.Where(b => b.PropertyId == propertyId && b.IsActive).OrderBy(b => b.Name).ToListAsync();

            return View(new Unit { PropertyId = propertyId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Unit model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            ModelState.Remove(nameof(Unit.Property));     // <-- added this
            ModelState.Remove(nameof(Unit.UnitType));     // <-- anded this

            var property = await LoadOwnedPropertyAsync(model.PropertyId, companyId.Value);
            if (property == null) return NotFound();

            // The unit type must genuinely belong to this company too - without
            // this check, a crafted form post could attach a unit to another
            // company's unit type.
            var typeOwned = await _boma.UnitTypes
                .AnyAsync(t => t.Id == model.UnitTypeId && t.CompanyId == companyId);
            if (!typeOwned)
            {
                ModelState.AddModelError(nameof(model.UnitTypeId), "Select a valid unit type.");
            }

            var reference = UnitReferences.Normalize(model.UnitNumber);
            if (reference.Length == 0)
            {
                ModelState.AddModelError(nameof(model.UnitNumber), "Use at least one letter or digit in the unit number.");
            }
            else if (await _boma.Units.AnyAsync(u => u.Property.CompanyId == companyId
                                                 && u.AccountReference == reference
                                                 && u.Id != model.Id))
            {
                ModelState.AddModelError(nameof(model.UnitNumber),
                    "Another unit in your company already has this number. Unit numbers must be unique because tenants type them as the payment account. Capital letters, spaces and dashes are ignored.");
            }

            if (!ModelState.IsValid)
            {
                ViewBag.Property = property;
                ViewBag.UnitTypes = await _boma.UnitTypes
                    .Where(t => t.CompanyId == companyId).OrderBy(t => t.Name).ToListAsync();
                ViewBag.Blocks = await _boma.PropertyBlocks.Where(b => b.PropertyId == model.PropertyId && b.IsActive).OrderBy(b => b.Name).ToListAsync();
                return View(model);
            }

            if (model.BlockId.HasValue && !await _boma.PropertyBlocks.AnyAsync(b => b.Id == model.BlockId && b.PropertyId == model.PropertyId && b.IsActive))
                return BadRequest("Select a block in this property.");

            _boma.Units.Add(model);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Added unit '{model.UnitNumber}'.";
            return RedirectToAction(nameof(Index), new { propertyId = model.PropertyId });
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            ModelState.Remove(nameof(Unit.Property));     // <-- added
            ModelState.Remove(nameof(Unit.UnitType));     // <-- added

            var unit = await _boma.Units
                .Include(u => u.Property)
                .FirstOrDefaultAsync(u => u.Id == id && u.Property.CompanyId == companyId);

            if (unit == null) return NotFound();

            ViewBag.Property = unit.Property;
            ViewBag.UnitTypes = await _boma.UnitTypes
                .Where(t => t.CompanyId == companyId).OrderBy(t => t.Name).ToListAsync();
            ViewBag.Blocks = await _boma.PropertyBlocks.Where(b => b.PropertyId == unit.PropertyId && b.IsActive).OrderBy(b => b.Name).ToListAsync();

            return View(unit);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(Unit model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var unit = await _boma.Units
                .Include(u => u.Property)
                .FirstOrDefaultAsync(u => u.Id == model.Id && u.Property.CompanyId == companyId);

            if (unit == null) return NotFound();

            var typeOwned = await _boma.UnitTypes
                .AnyAsync(t => t.Id == model.UnitTypeId && t.CompanyId == companyId);
            if (!typeOwned)
            {
                ModelState.AddModelError(nameof(model.UnitTypeId), "Select a valid unit type.");
            }

            if (!ModelState.IsValid)
            {
                ViewBag.Property = unit.Property;
                ViewBag.UnitTypes = await _boma.UnitTypes
                    .Where(t => t.CompanyId == companyId).OrderBy(t => t.Name).ToListAsync();
                ViewBag.Blocks = await _boma.PropertyBlocks.Where(b => b.PropertyId == unit.PropertyId && b.IsActive).OrderBy(b => b.Name).ToListAsync();
                return View(model);
            }

            if (model.BlockId.HasValue && !await _boma.PropertyBlocks.AnyAsync(b => b.Id == model.BlockId && b.PropertyId == unit.PropertyId && b.IsActive))
            {
                ModelState.AddModelError(nameof(model.BlockId), "Select a block in this property.");
                ViewBag.Property = unit.Property;
                ViewBag.UnitTypes = await _boma.UnitTypes.Where(t => t.CompanyId == companyId).OrderBy(t => t.Name).ToListAsync();
                ViewBag.Blocks = await _boma.PropertyBlocks.Where(b => b.PropertyId == unit.PropertyId && b.IsActive).OrderBy(b => b.Name).ToListAsync();
                return View(model);
            }

            unit.UnitNumber = model.UnitNumber;
            unit.UnitTypeId = model.UnitTypeId;
            unit.BlockId = model.BlockId;
            unit.MonthlyRentOverride = model.MonthlyRentOverride;
            unit.Status = model.Status;

            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Updated unit '{unit.UnitNumber}'.";
            return RedirectToAction(nameof(Index), new { propertyId = unit.PropertyId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var unit = await _boma.Units
                .Include(u => u.Property)
                .FirstOrDefaultAsync(u => u.Id == id && u.Property.CompanyId == companyId);

            if (unit == null) return NotFound();

            var propertyId = unit.PropertyId;

            _boma.Units.Remove(unit);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Removed unit '{unit.UnitNumber}'.";
            return RedirectToAction(nameof(Index), new { propertyId });
        }
    }
}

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
    [Authorize(Policy = "AreaAccess:boma:charge-types")]
    public class ChargeTypesController : Controller
    {
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;

        public ChargeTypesController(BomaDbContext boma, ICurrentCompanyContext companyContext)
        {
            _boma = boma;
            _companyContext = companyContext;
        }

        public async Task<IActionResult> Index()
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var types = await _boma.ChargeTypes
                .Where(t => t.CompanyId == companyId)
                .Include(t => t.Assignments)
                    .ThenInclude(a => a.Property)
                .Include(t => t.Assignments)
                    .ThenInclude(a => a.Unit)
                .Include(t => t.Assignments)
                    .ThenInclude(a => a.Lease).ThenInclude(l => l!.Tenant)
                .Include(t => t.Assignments)
                    .ThenInclude(a => a.Lease).ThenInclude(l => l!.Unit)
                .OrderBy(t => t.Name)
                .ToListAsync();

            return View(types);
        }

        [HttpGet]
        public IActionResult Create()
        {
            return View(new ChargeType());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(ChargeType model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            if (!ModelState.IsValid) return View(model);

            model.CompanyId = companyId.Value;
            _boma.ChargeTypes.Add(model);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Created charge type '{model.Name}'.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var type = await _boma.ChargeTypes
                .FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId);

            if (type == null) return NotFound();

            return View(type);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(ChargeType model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var type = await _boma.ChargeTypes
                .FirstOrDefaultAsync(t => t.Id == model.Id && t.CompanyId == companyId);

            if (type == null) return NotFound();

            if (!ModelState.IsValid) return View(model);

            if (type.IsMandatory && !model.IsMandatory)
            {
                var recurringAssignments = await _boma.ChargeTypeAssignments
                    .Where(a => a.ChargeTypeId == type.Id && a.IsActive).ToListAsync();
                foreach (var assignment in recurringAssignments) assignment.IsActive = false;
            }

            type.Name = model.Name;
            type.IsMandatory = model.IsMandatory;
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

            var type = await _boma.ChargeTypes
                .FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId);

            if (type == null) return NotFound();

            var hasAssignments = await _boma.ChargeTypeAssignments.AnyAsync(a => a.ChargeTypeId == id);
            if (hasAssignments)
            {
                TempData["StatusMessage"] = $"'{type.Name}' is assigned to a property or unit and cannot be removed. Remove those assignments first.";
                return RedirectToAction(nameof(Index));
            }

            _boma.ChargeTypes.Remove(type);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Removed '{type.Name}'.";
            return RedirectToAction(nameof(Index));
        }

        // ==================== ASSIGNMENTS ====================

        [HttpGet]
        public async Task<IActionResult> Assign(int chargeTypeId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var type = await _boma.ChargeTypes
                .FirstOrDefaultAsync(t => t.Id == chargeTypeId && t.CompanyId == companyId);

            if (type == null) return NotFound();

            ViewBag.ChargeType = type;
            await LoadAssignmentOptionsAsync(companyId.Value);

            return View(new ChargeTypeAssignment { ChargeTypeId = chargeTypeId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Assign(ChargeTypeAssignment model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            if (model.Frequency == ChargeFrequency.OneOff)                       // <-- here
            {
                ModelState.AddModelError(nameof(model.Frequency),
                    "One-off charges are added per lease from the lease page, or in bulk from Mid-month Charges.");
            }

            ModelState.Remove(nameof(ChargeTypeAssignment.ChargeType));
            ModelState.Remove(nameof(ChargeTypeAssignment.Property));
            ModelState.Remove(nameof(ChargeTypeAssignment.Unit));
            ModelState.Remove(nameof(ChargeTypeAssignment.Lease));

            var type = await _boma.ChargeTypes
                .FirstOrDefaultAsync(t => t.Id == model.ChargeTypeId && t.CompanyId == companyId);
            if (type == null) return NotFound();
            if (!type.IsMandatory)
            {
                TempData["StatusMessage"] = "Optional charge types are added directly to a selected invoice from Mid-month Charges.";
                return RedirectToAction(nameof(Index));
            }

            var targetCount = (model.PropertyId.HasValue ? 1 : 0)
                + (model.UnitId.HasValue ? 1 : 0) + (model.LeaseId.HasValue ? 1 : 0)
                + (model.AppliesCompanyWide ? 1 : 0);
            if (targetCount != 1)
            {
                ModelState.AddModelError(string.Empty, "Select exactly one target: all active tenants, property, unit, or tenant.");
            }

            var hasCompanyWideAssignment = await _boma.ChargeTypeAssignments.AnyAsync(a =>
                a.ChargeTypeId == type.Id && a.IsActive && a.AppliesCompanyWide);
            var hasOtherActiveAssignment = await _boma.ChargeTypeAssignments.AnyAsync(a =>
                a.ChargeTypeId == type.Id && a.IsActive);
            if ((model.AppliesCompanyWide && hasOtherActiveAssignment)
                || (!model.AppliesCompanyWide && hasCompanyWideAssignment))
                ModelState.AddModelError(string.Empty,
                    "Remove the existing active assignment before changing this charge between companywide and a narrower scope.");

            if (model.PropertyId != null)
            {
                var ownedProperty = await _boma.Properties
                    .AnyAsync(p => p.Id == model.PropertyId && p.CompanyId == companyId);
                if (!ownedProperty) ModelState.AddModelError(string.Empty, "Invalid property selected.");
            }

            if (model.UnitId != null && !await _boma.Units.AnyAsync(u => u.Id == model.UnitId && u.Property.CompanyId == companyId))
                ModelState.AddModelError(nameof(model.UnitId), "Select a valid unit.");

            if (model.LeaseId != null && !await _boma.Leases.AnyAsync(l => l.Id == model.LeaseId
                    && l.IsActive && l.Unit.Property.CompanyId == companyId))
                ModelState.AddModelError(nameof(model.LeaseId), "Select a current tenant in your company.");

            if (model.Amount <= 0)
                ModelState.AddModelError(nameof(model.Amount), "Amount must be greater than zero.");

            if (!ModelState.IsValid)
            {
                ViewBag.ChargeType = type;
                await LoadAssignmentOptionsAsync(companyId.Value);
                return View(model);
            }

            _boma.ChargeTypeAssignments.Add(model);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Assigned '{type.Name}' — KSh {model.Amount:N0} ({model.Frequency}).";
            return RedirectToAction(nameof(Index));
        }

        private async Task LoadAssignmentOptionsAsync(int companyId)
        {
            ViewBag.Properties = await _boma.Properties
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .OrderBy(p => p.Name).ToListAsync();
            ViewBag.Units = await _boma.Units
                .Where(u => u.Property.CompanyId == companyId && u.Property.IsActive)
                .OrderBy(u => u.Property.Name).ThenBy(u => u.UnitNumber)
                .Select(u => new AssignmentUnitOption(u.Id, u.Property.Name, u.UnitNumber)).ToListAsync();
            ViewBag.Tenants = await _boma.Leases
                .Where(l => l.IsActive && l.Unit.Property.CompanyId == companyId && l.Unit.Property.IsActive)
                .OrderBy(l => l.Tenant.Name)
                .Select(l => new AssignmentTenantOption(l.Id, l.Tenant.Name, l.Unit.Property.Name, l.Unit.UnitNumber))
                .ToListAsync();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveAssignment(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var assignment = await _boma.ChargeTypeAssignments
                .Include(a => a.ChargeType)
                .FirstOrDefaultAsync(a => a.Id == id && a.ChargeType.CompanyId == companyId);

            if (assignment == null) return NotFound();

            _boma.ChargeTypeAssignments.Remove(assignment);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = "Assignment removed.";
            return RedirectToAction(nameof(Index));
        }
    }

    public record AssignmentUnitOption(int Id, string PropertyName, string UnitNumber);
    public record AssignmentTenantOption(int Id, string TenantName, string PropertyName, string UnitNumber);
}

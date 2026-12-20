using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Threading.Tasks;
using System.Threading;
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
                    .ThenInclude(a => a.Block)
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

            return View(new ChargeTypeAssignment { ChargeTypeId = chargeTypeId, EffectiveFrom = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1) });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Assign(ChargeTypeAssignment model, CancellationToken ct)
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
            var targetCount = (model.PropertyId.HasValue ? 1 : 0) + (model.BlockId.HasValue ? 1 : 0)
                + (model.UnitId.HasValue ? 1 : 0) + (model.LeaseId.HasValue ? 1 : 0)
                + (model.AppliesCompanyWide ? 1 : 0);
            if (targetCount != 1)
            {
                ModelState.AddModelError(string.Empty, "Select exactly one target: all active tenants, property, block, unit, or tenant.");
            }

            if (model.PropertyId != null)
            {
                var ownedProperty = await _boma.Properties
                    .AnyAsync(p => p.Id == model.PropertyId && p.CompanyId == companyId);
                if (!ownedProperty) ModelState.AddModelError(string.Empty, "Invalid property selected.");
            }

            if (model.UnitId != null && !await _boma.Units.AnyAsync(u => u.Id == model.UnitId && u.Property.CompanyId == companyId))
                ModelState.AddModelError(nameof(model.UnitId), "Select a valid unit.");

            if (model.BlockId != null && !await _boma.PropertyBlocks.AnyAsync(b => b.Id == model.BlockId && b.Property.CompanyId == companyId && b.IsActive))
                ModelState.AddModelError(nameof(model.BlockId), "Select a valid active block in your company.");

            if (model.LeaseId != null && !await _boma.Leases.AnyAsync(l => l.Id == model.LeaseId
                    && l.IsActive && l.Unit.Property.CompanyId == companyId))
                ModelState.AddModelError(nameof(model.LeaseId), "Select a current tenant in your company.");

            if (model.Amount <= 0)
                ModelState.AddModelError(nameof(model.Amount), "Amount must be greater than zero.");

            var duplicateAssignment = await _boma.ChargeTypeAssignments.AnyAsync(a => a.IsActive && a.ChargeTypeId == type.Id
                && ((model.AppliesCompanyWide && a.AppliesCompanyWide)
                    || (model.PropertyId.HasValue && a.PropertyId == model.PropertyId)
                    || (model.BlockId.HasValue && a.BlockId == model.BlockId)
                    || (model.UnitId.HasValue && a.UnitId == model.UnitId)
                    || (model.LeaseId.HasValue && a.LeaseId == model.LeaseId)), ct);
            if (duplicateAssignment) ModelState.AddModelError(string.Empty, "This charge type already has an active assignment at that scope. Edit its existing assignment instead of adding a duplicate.");

            if (model.EffectiveFrom.HasValue && model.EffectiveTo.HasValue && model.EffectiveTo.Value.Date < model.EffectiveFrom.Value.Date)
                ModelState.AddModelError(nameof(model.EffectiveTo), "The end period must not be before the start period.");

            if (model.EffectiveFrom.HasValue) model.EffectiveFrom = new DateTime(model.EffectiveFrom.Value.Year, model.EffectiveFrom.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            if (model.EffectiveTo.HasValue) model.EffectiveTo = new DateTime(model.EffectiveTo.Value.Year, model.EffectiveTo.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc);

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
            ViewBag.Blocks = await _boma.PropertyBlocks.Where(b => b.Property.CompanyId == companyId && b.IsActive)
                .OrderBy(b => b.Property.Name).ThenBy(b => b.Name)
                .Select(b => new AssignmentBlockOption(b.Id, b.Property.Name, b.Name)).ToListAsync();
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
    public record AssignmentBlockOption(int Id, string PropertyName, string Name);
}

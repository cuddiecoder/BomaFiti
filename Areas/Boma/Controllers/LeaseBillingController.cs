using BomaFiti.Models;
using BomaFiti.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Trustline.Boma.Data;
using Trustline.Boma.Models;

namespace BomaFiti.Areas.Boma.Controllers;

[Area("Boma")]
[Authorize(Policy = "ModuleAccess:boma")]
[Authorize(Policy = "AreaAccess:boma:lease-charges")]
public sealed class LeaseBillingController(BomaDbContext db, ICurrentCompanyContext company) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Setup(int leaseId, CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        var lease = await db.Leases.Include(l => l.Tenant).Include(l => l.Unit).ThenInclude(u => u.Property)
            .FirstOrDefaultAsync(l => l.Id == leaseId && l.Unit.Property.CompanyId == companyId, ct);
        if (lease == null) return NotFound();
        var period = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var types = await db.ChargeTypes.AsNoTracking().Where(t => t.CompanyId == companyId).OrderBy(t => t.Name).ToListAsync(ct);
        var assignments = await db.ChargeTypeAssignments.Include(a => a.ChargeType)
            .Where(a => a.IsActive && a.ChargeType.CompanyId == companyId
                && (!a.EffectiveFrom.HasValue || a.EffectiveFrom <= period)
                && (!a.EffectiveTo.HasValue || a.EffectiveTo >= period)
                && (a.AppliesCompanyWide || a.PropertyId == lease.Unit.PropertyId || a.BlockId == lease.Unit.BlockId
                    || a.UnitId == lease.UnitId || a.LeaseId == lease.Id))
            .ToListAsync(ct);
        var matching = assignments.GroupBy(a => a.ChargeTypeId).ToDictionary(g => g.Key,
            g => g.OrderByDescending(a => Specificity(a, lease.Unit.BlockId)).ThenByDescending(a => a.Id).First());
        var vm = new LeaseBillingSetupViewModel
        {
            LeaseId = lease.Id, TenantName = lease.Tenant.Name, PropertyName = lease.Unit.Property.Name,
            UnitNumber = lease.Unit.UnitNumber, BillRent = lease.BillRent, BillWater = lease.BillWater,
            Charges = types.Select(type =>
            {
                matching.TryGetValue(type.Id, out var assignment);
                return new LeaseBillingChargeOption
                {
                    ChargeTypeId = type.Id, Name = type.Name,
                    Enabled = assignment != null && !assignment.IsExcluded,
                    Amount = assignment?.Amount ?? 0,
                    Frequency = assignment?.Frequency ?? ChargeFrequency.Monthly,
                    EffectiveFrom = assignment?.EffectiveFrom,
                    EffectiveTo = assignment?.EffectiveTo,
                    AppliedFrom = assignment == null ? null : ScopeLabel(assignment)
                };
            }).ToList()
        };
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Setup(LeaseBillingSetupViewModel model, CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        var lease = await db.Leases.Include(l => l.Tenant).Include(l => l.Unit).ThenInclude(u => u.Property)
            .FirstOrDefaultAsync(l => l.Id == model.LeaseId && l.Unit.Property.CompanyId == companyId, ct);
        if (lease == null) return NotFound();
        var types = await db.ChargeTypes.Where(t => t.CompanyId == companyId).ToDictionaryAsync(t => t.Id, ct);
        if (model.Charges.Select(x => x.ChargeTypeId).Distinct().Count() != model.Charges.Count
            || model.Charges.Any(x => !types.ContainsKey(x.ChargeTypeId))) return BadRequest("Invalid or duplicate charge type.");
        foreach (var option in model.Charges)
        {
            if (option.Enabled && !Enum.IsDefined(option.Frequency) || option.Frequency == ChargeFrequency.OneOff)
                ModelState.AddModelError($"Charges[{model.Charges.IndexOf(option)}].Frequency", "Choose a recurring frequency.");
            if (option.Enabled && option.Amount <= 0)
                ModelState.AddModelError($"Charges[{model.Charges.IndexOf(option)}].Amount", "Enter an amount greater than zero for each charge that is billed.");
            if (option.EffectiveFrom.HasValue && option.EffectiveTo.HasValue && option.EffectiveTo.Value.Date < option.EffectiveFrom.Value.Date)
                ModelState.AddModelError($"Charges[{model.Charges.IndexOf(option)}].EffectiveTo", "End month must not be before the start month.");
        }
        if (!ModelState.IsValid)
        {
            model.TenantName = lease.Tenant.Name; model.PropertyName = lease.Unit.Property.Name; model.UnitNumber = lease.Unit.UnitNumber;
            return View(model);
        }

        lease.BillRent = model.BillRent;
        lease.BillWater = model.BillWater;

        var currentMonth = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var typeIds = types.Keys.ToArray();
        var existingDirect = await db.ChargeTypeAssignments
            .Where(a => a.LeaseId == lease.Id && typeIds.Contains(a.ChargeTypeId)).ToListAsync(ct);
        foreach (var option in model.Charges)
        {
            var direct = existingDirect.Where(a => a.ChargeTypeId == option.ChargeTypeId).ToList();
            var activeDirect = direct.Where(a => a.IsActive).OrderByDescending(a => a.Id).FirstOrDefault();
            foreach (var old in direct) old.IsActive = false;
            if (option.Enabled) continue;
            // A lease level exclusion is needed only when a broader active rule currently bills this type.
            var broaderExists = await db.ChargeTypeAssignments.AnyAsync(a => a.IsActive && a.ChargeTypeId == option.ChargeTypeId
                && a.LeaseId != lease.Id && (!a.EffectiveFrom.HasValue || a.EffectiveFrom <= currentMonth)
                && (!a.EffectiveTo.HasValue || a.EffectiveTo >= currentMonth)
                && (a.AppliesCompanyWide || a.PropertyId == lease.Unit.PropertyId || a.BlockId == lease.Unit.BlockId || a.UnitId == lease.UnitId), ct);
            if (broaderExists || activeDirect?.IsExcluded == true)
            {
                var exclusion = activeDirect?.IsExcluded == true ? activeDirect : direct.FirstOrDefault(a => a.IsExcluded);
                if (exclusion == null)
                {
                    exclusion = new ChargeTypeAssignment { ChargeTypeId = option.ChargeTypeId, LeaseId = lease.Id, Amount = 0, IsExcluded = true };
                    db.ChargeTypeAssignments.Add(exclusion);
                }
                exclusion.IsActive = true;
                exclusion.EffectiveFrom = currentMonth;
                exclusion.EffectiveTo = null;
            }
        }
        foreach (var option in model.Charges.Where(x => x.Enabled))
        {
            db.ChargeTypeAssignments.Add(new ChargeTypeAssignment
            {
                ChargeTypeId = option.ChargeTypeId, LeaseId = lease.Id, Amount = option.Amount,
                Frequency = option.Frequency, IsActive = true, IsExcluded = false,
                EffectiveFrom = MonthStart(option.EffectiveFrom) ?? currentMonth, EffectiveTo = MonthStart(option.EffectiveTo)
            });
        }
        await db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"Saved recurring billing choices for {lease.Tenant.Name}. The next invoice will use the narrowest matching rule.";
        return RedirectToAction("Detail", "Leases", new { id = lease.Id });
    }

    private static int Specificity(ChargeTypeAssignment a, int? blockId) => a.LeaseId.HasValue ? 5 : a.UnitId.HasValue ? 4
        : a.BlockId.HasValue && a.BlockId == blockId ? 3 : a.PropertyId.HasValue ? 2 : a.AppliesCompanyWide ? 1 : 0;
    private static string ScopeLabel(ChargeTypeAssignment a) => a.LeaseId.HasValue ? "This tenant" : a.UnitId.HasValue ? "This unit"
        : a.BlockId.HasValue ? "This block" : a.PropertyId.HasValue ? "This property" : "Company-wide";
    private static DateTime? MonthStart(DateTime? value) => value.HasValue
        ? new DateTime(value.Value.Year, value.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc) : null;
}

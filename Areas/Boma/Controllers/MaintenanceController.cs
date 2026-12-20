using BomaFiti.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using BomaFiti.Models;

namespace BomaFiti.Areas.Boma.Controllers;

[Area("Boma")]
[Authorize(Policy = "ModuleAccess:boma")]
[Authorize(Policy = "AreaAccess:boma:maintenance")]
public sealed class MaintenanceController(BomaDbContext db, ICurrentCompanyContext company, UserManager<ApplicationUser> users) : Controller
{
    public async Task<IActionResult> Index(MaintenanceStatus? status, int? propertyId, CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        var query = db.MaintenanceRequests.AsNoTracking().Include(x => x.Property).Include(x => x.Unit)
            .Where(x => x.CompanyId == companyId);
        if (status.HasValue) query = query.Where(x => x.Status == status.Value);
        if (propertyId.HasValue) query = query.Where(x => x.PropertyId == propertyId.Value);
        ViewBag.Properties = await db.Properties.AsNoTracking().Where(x => x.CompanyId == companyId).OrderBy(x => x.Name).ToListAsync(ct);
        ViewBag.TeamMembers = await users.Users.Where(x => x.CompanyId == companyId && x.TenantId == null)
            .OrderBy(x => x.FullName).Select(x => new TeamMemberOption(x.Id, x.FullName)).ToListAsync(ct);
        ViewBag.Status = status;
        return View(await query.OrderBy(x => x.Status).ThenByDescending(x => x.CreatedAtUtc).Take(500).ToListAsync(ct));
    }

    [HttpGet]
    public async Task<IActionResult> Create(int? propertyId, CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        await LoadOptions(companyId.Value, propertyId, ct);
        return View(new MaintenanceRequest { PropertyId = propertyId ?? 0 });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(MaintenanceRequest model, CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        ModelState.Remove(nameof(MaintenanceRequest.Property)); ModelState.Remove(nameof(MaintenanceRequest.Unit));
        var property = await db.Properties.FirstOrDefaultAsync(x => x.Id == model.PropertyId && x.CompanyId == companyId, ct);
        if (property == null) ModelState.AddModelError(nameof(model.PropertyId), "Choose a property in your company.");
        if (model.UnitId.HasValue && !await db.Units.AnyAsync(x => x.Id == model.UnitId && x.PropertyId == model.PropertyId && x.Property.CompanyId == companyId, ct))
            ModelState.AddModelError(nameof(model.UnitId), "Choose a unit in the selected property.");
        if (!Enum.IsDefined(model.Priority)) ModelState.AddModelError(nameof(model.Priority), "Choose a valid priority.");
        if (!ModelState.IsValid) { await LoadOptions(companyId.Value, model.PropertyId, ct); return View(model); }
        var creator = await users.GetUserAsync(User);
        model.CompanyId = companyId.Value; model.Status = MaintenanceStatus.Submitted;
        model.CreatedByUserId = creator?.Id; model.CreatedByName = creator?.FullName;
        model.CreatedAtUtc = model.UpdatedAtUtc = DateTime.UtcNow;
        db.MaintenanceRequests.Add(model);
        await db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = "Maintenance request submitted.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, MaintenanceStatus status, string? assignedToUserId,
        decimal? estimatedCost, decimal? finalCost, CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        var item = await db.MaintenanceRequests.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (item == null) return NotFound();
        if (!Enum.IsDefined(status)) return BadRequest("Invalid maintenance status.");
        if ((estimatedCost < 0) || (finalCost < 0)) { TempData["StatusMessage"] = "Costs cannot be negative."; return RedirectToAction(nameof(Index)); }
        if (!string.IsNullOrWhiteSpace(assignedToUserId))
        {
            var assignee = await users.FindByIdAsync(assignedToUserId);
            if (assignee == null || assignee.CompanyId != companyId || assignee.TenantId != null) return BadRequest("Choose a team member in your company.");
            item.AssignedToUserId = assignee.Id; item.AssignedToName = assignee.FullName;
            if (status == MaintenanceStatus.Submitted) status = MaintenanceStatus.Assigned;
        }
        item.Status = status; item.EstimatedCost = estimatedCost; item.FinalCost = finalCost;
        item.UpdatedAtUtc = DateTime.UtcNow;
        item.CompletedAtUtc = status == MaintenanceStatus.Completed ? item.CompletedAtUtc ?? DateTime.UtcNow : null;
        await db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = "Maintenance request updated.";
        return RedirectToAction(nameof(Index));
    }

    private async Task LoadOptions(int companyId, int? selected, CancellationToken ct)
    {
        ViewBag.Properties = await db.Properties.Where(x => x.CompanyId == companyId && x.IsActive).OrderBy(x => x.Name).ToListAsync(ct);
        ViewBag.Units = await db.Units.Where(x => x.Property.CompanyId == companyId).Include(x => x.Property)
            .OrderBy(x => x.Property.Name).ThenBy(x => x.UnitNumber)
            .Select(x => new MaintenanceUnitOption(x.Id, x.PropertyId, x.Property.Name, x.UnitNumber)).ToListAsync(ct);
    }
}

public sealed record TeamMemberOption(string Id, string Name);
public sealed record MaintenanceUnitOption(int Id, int PropertyId, string PropertyName, string UnitNumber);

using BomaFiti.Models;
using BomaFiti.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Trustline.Boma.Data;
using Trustline.Boma.Models;

namespace BomaFiti.Areas.Boma.Controllers;

[Area("Boma")]
[Authorize(Policy = "ModuleAccess:boma")]
[Authorize(Policy = "AreaAccess:boma:expenses")]
public sealed class ExpensesController(BomaDbContext db, ICurrentCompanyContext company, UserManager<ApplicationUser> users) : Controller
{
    public async Task<IActionResult> Index(PropertyExpenseStatus? status, int? propertyId, string? month, CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        var query = db.PropertyExpenses.AsNoTracking().Include(x => x.Property).Include(x => x.Block).Where(x => x.CompanyId == companyId);
        if (status.HasValue) query = query.Where(x => x.Status == status.Value);
        if (propertyId.HasValue) query = query.Where(x => x.PropertyId == propertyId.Value);
        var summary = db.PropertyExpenses.AsNoTracking().Where(x => x.CompanyId == companyId);
        if (propertyId.HasValue) summary = summary.Where(x => x.PropertyId == propertyId.Value);
        if (DateTime.TryParseExact(month, "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed))
        {
            var start = new DateTime(parsed.Year, parsed.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            query = query.Where(x => x.ExpenseDate >= start && x.ExpenseDate < start.AddMonths(1));
            summary = summary.Where(x => x.ExpenseDate >= start && x.ExpenseDate < start.AddMonths(1));
        }
        ViewBag.PaidTotal = await summary.Where(x => x.Status == PropertyExpenseStatus.Paid).SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
        ViewBag.ApprovedTotal = await summary.Where(x => x.Status == PropertyExpenseStatus.Approved).SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
        ViewBag.PendingCount = await summary.CountAsync(x => x.Status == PropertyExpenseStatus.PendingApproval, ct);
        ViewBag.Properties = await db.Properties.AsNoTracking().Where(x => x.CompanyId == companyId).OrderBy(x => x.Name).ToListAsync(ct);
        ViewBag.Status = status; ViewBag.Month = month;
        return View(await query.OrderByDescending(x => x.ExpenseDate).ThenByDescending(x => x.Id).Take(500).ToListAsync(ct));
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        ViewBag.Properties = await db.Properties.Where(x => x.CompanyId == companyId && x.IsActive).OrderBy(x => x.Name).ToListAsync(ct);
        await LoadBlocks(companyId.Value, ct);
        return View(new PropertyExpense { ExpenseDate = DateTime.UtcNow.Date });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(PropertyExpense model, CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        ModelState.Remove(nameof(PropertyExpense.Property)); ModelState.Remove(nameof(PropertyExpense.Block));
        if (!await db.Properties.AnyAsync(x => x.Id == model.PropertyId && x.CompanyId == companyId, ct))
            ModelState.AddModelError(nameof(model.PropertyId), "Choose a property in your company.");
        if (model.BlockId.HasValue && !await db.PropertyBlocks.AnyAsync(x => x.Id == model.BlockId && x.PropertyId == model.PropertyId, ct))
            ModelState.AddModelError(nameof(model.BlockId), "Choose a block in the selected property.");
        if (model.Amount <= 0) ModelState.AddModelError(nameof(model.Amount), "Amount must be greater than zero.");
        if (model.ExpenseDate > DateTime.UtcNow.Date.AddDays(1)) ModelState.AddModelError(nameof(model.ExpenseDate), "Expense date cannot be in the future.");
        if (!ModelState.IsValid)
        {
            ViewBag.Properties = await db.Properties.Where(x => x.CompanyId == companyId && x.IsActive).OrderBy(x => x.Name).ToListAsync(ct);
            await LoadBlocks(companyId.Value, ct);
            return View(model);
        }
        var creator = await users.GetUserAsync(User);
        model.CompanyId = companyId.Value; model.Status = PropertyExpenseStatus.PendingApproval;
        model.ExpenseDate = DateTime.SpecifyKind(model.ExpenseDate.Date, DateTimeKind.Utc);
        model.CreatedByUserId = creator?.Id; model.CreatedByName = creator?.FullName; model.CreatedAtUtc = DateTime.UtcNow;
        db.PropertyExpenses.Add(model);
        await db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = "Expense submitted for owner approval.";
        return RedirectToAction(nameof(Index));
    }

    private async Task LoadBlocks(int companyId, CancellationToken ct) =>
        ViewBag.Blocks = await db.PropertyBlocks.AsNoTracking().Where(x => x.Property.CompanyId == companyId && x.IsActive)
            .OrderBy(x => x.Property.Name).ThenBy(x => x.Name)
            .Select(x => new ExpenseBlockOption(x.Id, x.PropertyId, x.Property.Name, x.Name)).ToListAsync(ct);

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = AppRoles.Owner)]
    public async Task<IActionResult> Review(int id, bool approve, CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        var item = await db.PropertyExpenses.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (item == null) return NotFound();
        if (item.Status != PropertyExpenseStatus.PendingApproval) return BadRequest("Only pending expenses can be reviewed.");
        var reviewer = await users.GetUserAsync(User);
        item.Status = approve ? PropertyExpenseStatus.Approved : PropertyExpenseStatus.Rejected;
        item.ReviewedByUserId = reviewer?.Id; item.ReviewedByName = reviewer?.FullName; item.ReviewedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = AppRoles.Owner)]
    public async Task<IActionResult> MarkPaid(int id, CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        var item = await db.PropertyExpenses.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (item == null) return NotFound();
        if (item.Status != PropertyExpenseStatus.Approved) return BadRequest("Approve the expense before marking it paid.");
        item.Status = PropertyExpenseStatus.Paid; item.PaidAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return RedirectToAction(nameof(Index));
    }
}

public sealed record ExpenseBlockOption(int Id, int PropertyId, string PropertyName, string Name);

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
    [Authorize(Policy = "AreaAccess:boma:leases")]
    public class LeasesController : Controller
    {
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly ICurrentPropertyScope _propertyScope;

        public LeasesController(BomaDbContext boma, ICurrentCompanyContext companyContext, ICurrentPropertyScope propertyScope)
        {
            _boma = boma;
            _companyContext = companyContext;
            _propertyScope = propertyScope;
        }

        public async Task<IActionResult> Index(int? propertyId, int? unitTypeId, string? status)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            // Leases don't carry CompanyId directly - scoped through Unit -> Property.
            var query = _boma.Leases
                .Include(l => l.Tenant)
                .Include(l => l.Unit).ThenInclude(u => u.Property)
                .Include(l => l.Deposit)
                .Where(l => l.Unit.Property.CompanyId == companyId);
            if (propertyId != null) query = query.Where(l => l.Unit.PropertyId == propertyId);
            if (unitTypeId != null) query = query.Where(l => l.Unit.UnitTypeId == unitTypeId);
            if (status == "active") query = query.Where(l => l.IsActive && l.Status == LeaseStatus.Active);
            if (status == "notice") query = query.Where(l => l.IsActive && l.Status == LeaseStatus.NoticeGiven);
            if (status == "renewed") query = query.Where(l => l.IsActive && l.Status == LeaseStatus.Renewed);
            if (status == "ended") query = query.Where(l => !l.IsActive && l.Status == LeaseStatus.Ended);
            var leases = await query
                .OrderByDescending(l => l.IsActive).ThenBy(l => l.StartDate)
                .ToListAsync();

            ViewBag.Properties = await _boma.Properties.Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.Name).ToListAsync();
            ViewBag.SelectedPropertyId = propertyId;
            ViewBag.UnitTypes = await _boma.UnitTypes.Where(t => t.CompanyId == companyId && (propertyId == null || _boma.Units.Any(u => u.UnitTypeId == t.Id && u.PropertyId == propertyId))).OrderBy(t => t.Name).ToListAsync();

            return View(leases);
        }

        [HttpGet]
        public async Task<IActionResult> ExportCsv(int? propertyId, int? unitTypeId, string? status, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var query = _boma.Leases.AsNoTracking()
                .Include(l => l.Tenant)
                .Include(l => l.Unit).ThenInclude(u => u.Property)
                .Include(l => l.Unit).ThenInclude(u => u.UnitType)
                .Include(l => l.Deposit)
                .Where(l => l.Unit.Property.CompanyId == companyId);
            if (propertyId != null) query = query.Where(l => l.Unit.PropertyId == propertyId);
            if (unitTypeId != null) query = query.Where(l => l.Unit.UnitTypeId == unitTypeId);
            if (status == "active") query = query.Where(l => l.IsActive && l.Status == LeaseStatus.Active);
            if (status == "notice") query = query.Where(l => l.IsActive && l.Status == LeaseStatus.NoticeGiven);
            if (status == "renewed") query = query.Where(l => l.IsActive && l.Status == LeaseStatus.Renewed);
            if (status == "ended") query = query.Where(l => !l.IsActive && l.Status == LeaseStatus.Ended);
            var leases = await query.OrderBy(l => l.Unit.Property.Name).ThenBy(l => l.Unit.UnitNumber).ToListAsync(ct);
            var leaseIds = leases.Select(l => l.Id).ToList();
            var balances = await _boma.Invoices.AsNoTracking()
                .Where(i => i.CompanyId == companyId && leaseIds.Contains(i.LeaseId) && i.Status != InvoiceStatus.Void)
                .GroupBy(i => i.LeaseId)
                .Select(g => new { LeaseId = g.Key, Balance = g.Sum(i => i.TotalAmount - i.AmountPaid) })
                .ToDictionaryAsync(x => x.LeaseId, x => x.Balance, ct);
            var bytes = BomaExcelCsv.Create(
                new[] { "Tenant", "Phone", "Email", "Property", "Unit", "House type", "Status", "Start date", "End date", "Monthly rent", "Deposit paid", "Balance" },
                leases.Select(l => new object?[] { l.Tenant.Name, l.Tenant.Phone, l.Tenant.Email, l.Unit.Property.Name,
                    l.Unit.UnitNumber, l.Unit.UnitType.Name, l.Status.ToString(), l.StartDate, l.EndDate,
                    l.Unit.MonthlyRentOverride ?? l.Unit.UnitType.DefaultRent, l.Deposit?.AmountPaid ?? 0m,
                    balances.GetValueOrDefault(l.Id) }));
            return File(bytes, "text/csv; charset=utf-8", $"leases-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        [HttpGet]
        public async Task<IActionResult> Create(int? propertyId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            if (propertyId.HasValue && !_propertyScope.PropertyIds.Contains(propertyId.Value)) return Forbid();
            if (!propertyId.HasValue && _propertyScope.SelectedPropertyId.HasValue) propertyId = _propertyScope.SelectedPropertyId;
            await LoadFormOptionsAsync(companyId.Value, propertyId);
            ViewBag.SelectedPropertyId = propertyId;
            return View(new Lease { StartDate = DateTime.UtcNow.Date, BillingDay = 1 });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Lease model, int propertyId)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            ModelState.Remove(nameof(Lease.Unit));
            ModelState.Remove(nameof(Lease.Tenant));
            ModelState.Remove(nameof(Lease.Deposit));
            ModelState.Remove("propertyId");

            if (!_propertyScope.PropertyIds.Contains(propertyId)) return Forbid();

            model.StartDate = DateTime.SpecifyKind(model.StartDate, DateTimeKind.Utc);
            if (model.EndDate != null)
                model.EndDate = DateTime.SpecifyKind(model.EndDate.Value, DateTimeKind.Utc);

            var unitOwned = await _boma.Units
                .AnyAsync(u => u.Id == model.UnitId && u.PropertyId == propertyId && u.Property.CompanyId == companyId && u.Status == UnitStatus.Vacant);
            var tenantOwned = await _boma.Tenants
                .AnyAsync(t => t.Id == model.TenantId && t.CompanyId == companyId &&
                    !_boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.PropertyId != propertyId));

            if (!unitOwned) ModelState.AddModelError(nameof(model.UnitId), "Select a valid unit.");
            if (!tenantOwned) ModelState.AddModelError(nameof(model.TenantId), "Select a valid tenant.");
            if (tenantOwned && await _boma.Leases.AnyAsync(l => l.TenantId == model.TenantId && l.Unit.Property.CompanyId == companyId && l.IsActive))
            {
                ModelState.AddModelError(nameof(model.TenantId), "This tenant already has an active lease.");
            }

            // A unit shouldn't carry two active leases at once.
            if (unitOwned)
            {
                var alreadyLeased = await _boma.Leases
                    .AnyAsync(l => l.UnitId == model.UnitId && l.Unit.Property.CompanyId == companyId && l.IsActive);
                if (alreadyLeased)
                {
                    ModelState.AddModelError(nameof(model.UnitId), "This unit already has an active lease.");
                }
            }

            if (!ModelState.IsValid)
            {
                await LoadFormOptionsAsync(companyId.Value, propertyId);
                ViewBag.SelectedPropertyId = propertyId;
                return View(model);
            }

            model.IsActive = true;
            _boma.Leases.Add(model);
            await _boma.SaveChangesAsync(); // need model.Id before creating the Deposit

            // The deposit is created automatically alongside the lease,
            // marked Held - it is paid at move-in, not something processed
            // separately after the fact.
            if (model.DepositAmount > 0)
            {
                _boma.Deposits.Add(new Deposit
                {
                    LeaseId = model.Id,
                    AmountPaid = model.DepositAmount,
                    PaidDate = model.StartDate,
                    Status = DepositStatus.Held
                });
            }

            // Mark the unit Occupied - a lease being created means someone is
            // moving in.
            var unit = await _boma.Units.FirstOrDefaultAsync(u => u.Id == model.UnitId && u.Property.CompanyId == companyId.Value);
            if (unit != null) unit.Status = UnitStatus.Occupied;

            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = "Lease created.";
            return RedirectToAction(nameof(Detail), new { id = model.Id });
        }

        public async Task<IActionResult> Detail(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var lease = await _boma.Leases
                .Include(l => l.Tenant)
                .Include(l => l.Unit).ThenInclude(u => u.Property)
                .Include(l => l.Unit).ThenInclude(u => u.UnitType)
                .Include(l => l.Deposit).ThenInclude(d => d!.Deductions)
                .Include(l => l.Deposit).ThenInclude(d => d!.Refund)
                .FirstOrDefaultAsync(l => l.Id == id && l.Unit.Property.CompanyId == companyId);

            if (lease == null) return NotFound();

            return View(lease);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EndLease(int id, bool keepOutstandingDebt = false)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var lease = await _boma.Leases
                .Include(l => l.Unit)
                .FirstOrDefaultAsync(l => l.Id == id && l.Unit.Property.CompanyId == companyId);

            if (lease == null) return NotFound();

            var balance = await _boma.Invoices.Where(i => i.CompanyId == companyId && i.LeaseId == id && i.Status != InvoiceStatus.Void)
                .SumAsync(i => (decimal?)(i.TotalAmount - i.AmountPaid)) ?? 0m;
            if (balance > 0 && !keepOutstandingDebt)
            {
                TempData["ErrorMessage"] = $"This lease has KSh {balance:N2} outstanding. Confirm ending with the balance kept as debt.";
                return RedirectToAction(nameof(Detail), new { id });
            }

            lease.IsActive = false;
            lease.EndDate = DateTime.UtcNow.Date;
            lease.Status = LeaseStatus.Ended;
            lease.Unit.Status = UnitStatus.Vacant;

            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = "Lease ended. Process the deposit refund from this page when ready.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetStatus(int id, LeaseStatus status)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            if (status is not (LeaseStatus.Active or LeaseStatus.NoticeGiven or LeaseStatus.Renewed)) return BadRequest();
            var lease = await _boma.Leases.FirstOrDefaultAsync(l => l.Id == id && l.Unit.Property.CompanyId == companyId);
            if (lease == null) return NotFound();
            if (!lease.IsActive) return BadRequest("Ended leases remain archived.");
            lease.Status = status;
            await _boma.SaveChangesAsync();
            TempData["StatusMessage"] = $"Lease status set to {status}.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        private async Task LoadFormOptionsAsync(int companyId, int? propertyId)
        {
            ViewBag.Properties = await _boma.Properties.AsNoTracking()
                .Where(p => p.CompanyId == companyId && _propertyScope.PropertyIds.Contains(p.Id))
                .OrderBy(p => p.Name).ToListAsync();

            ViewBag.Tenants = await _boma.Tenants
                .Where(t => t.CompanyId == companyId
                         && propertyId.HasValue
                         && !_boma.Leases.Any(l => l.TenantId == t.Id && l.IsActive)
                         && !_boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.PropertyId != propertyId.Value))
                .OrderBy(t => t.Name)
                .ToListAsync();

            // Only vacant units are offered - an occupied unit shouldn't be
            // leasable a second time from this screen.
            ViewBag.Units = await _boma.Units
                .Include(u => u.Property)
                .Include(u => u.UnitType)
                .Where(u => u.Property.CompanyId == companyId && u.Status == UnitStatus.Vacant &&
                    propertyId.HasValue && u.PropertyId == propertyId.Value && _propertyScope.PropertyIds.Contains(u.PropertyId))
                .OrderBy(u => u.Property.Name).ThenBy(u => u.UnitNumber)
                .ToListAsync();
        }
    }
}

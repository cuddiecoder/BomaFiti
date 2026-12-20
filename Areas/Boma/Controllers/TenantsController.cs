using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using BomaFiti.Services;
using BomaFiti.Services.Boma;
using BomaFiti.Models;
using BomaTenant = Trustline.Boma.Models.Tenant;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:tenants")]
    public class TenantsController : Controller
    {
        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IEmailSender _emailSender;
        private readonly IConfiguration _configuration;

        public TenantsController(
            BomaDbContext boma,
            ICurrentCompanyContext companyContext,
            UserManager<ApplicationUser> userManager,
            IEmailSender emailSender,
            IConfiguration configuration)
        {
            _boma = boma;
            _companyContext = companyContext;
            _userManager = userManager;
            _emailSender = emailSender;
            _configuration = configuration;
        }

        public async Task<IActionResult> Index(string? q, int? propertyId, int? unitTypeId, string? status, string? allocated, string? arrears, DateTime? endFrom, DateTime? endTo, int page = 1, string? sort = null)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var query = _boma.Tenants.Where(t => t.CompanyId == companyId);
            if (status == null)
                query = query.Where(t => !_boma.Leases.Any(l => l.TenantId == t.Id && !l.IsActive && l.Status == LeaseStatus.Ended)
                    || _boma.Leases.Any(l => l.TenantId == t.Id && l.IsActive));
            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim().ToLower();
                query = query.Where(t => t.Name.ToLower().Contains(term) || (t.Phone ?? "").Contains(term) || (t.NationalId ?? "").ToLower().Contains(term)
                    || _boma.Leases.Any(l => l.TenantId == t.Id && (l.Unit.UnitNumber.ToLower().Contains(term) || l.Unit.Property.Name.ToLower().Contains(term))));
            }
            if (propertyId != null) query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.PropertyId == propertyId));
            if (unitTypeId != null) query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.UnitTypeId == unitTypeId));
            if (status == "active") query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.Status == LeaseStatus.Active));
            if (status == "notice") query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.Status == LeaseStatus.NoticeGiven));
            if (status == "ended") query = query.Where(t => !_boma.Leases.Any(l => l.TenantId == t.Id && l.IsActive) && _boma.Leases.Any(l => l.TenantId == t.Id && l.Status == LeaseStatus.Ended));
            if (allocated == "yes") query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.IsActive));
            if (allocated == "no") query = query.Where(t => !_boma.Leases.Any(l => l.TenantId == t.Id && l.IsActive));
            var owing = _boma.Invoices.Where(i => i.CompanyId == companyId && i.Status != InvoiceStatus.Void && i.TotalAmount > i.AmountPaid);
            var waterOwing = _boma.WaterBills.Where(b => b.CompanyId == companyId && b.Amount >
                (b.Allocations.Where(a => a.Payment.Status == PaymentStatus.Posted).Sum(a => (decimal?)a.Amount) ?? 0m));
            if (arrears == "yes") query = query.Where(t => owing.Any(i => i.Lease.TenantId == t.Id) || waterOwing.Any(b => b.Lease.TenantId == t.Id));
            if (arrears == "no") query = query.Where(t => !owing.Any(i => i.Lease.TenantId == t.Id) && !waterOwing.Any(b => b.Lease.TenantId == t.Id));
            if (endFrom != null) query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.EndDate >= endFrom));
            if (endTo != null) query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.EndDate < endTo.Value.Date.AddDays(1)));
            var total = await query.CountAsync();
            page = Math.Max(1, page);
            query = sort == "desc" ? query.OrderByDescending(t => t.Name) : query.OrderBy(t => t.Name);
            var tenants = await query.Skip((page - 1) * 50).Take(50).ToListAsync();
            var ids = tenants.Select(t => t.Id).ToList();
            ViewBag.AllocatedIds = await _boma.Leases.Where(l => ids.Contains(l.TenantId) && l.IsActive).Select(l => l.TenantId).Distinct().ToListAsync();
            var tenantProperties = await _boma.Leases.AsNoTracking()
                .Where(l => ids.Contains(l.TenantId))
                .OrderByDescending(l => l.IsActive).ThenByDescending(l => l.StartDate)
                .Select(l => new { l.TenantId, PropertyName = l.Unit.Property.Name })
                .ToListAsync();
            ViewBag.TenantProperties = tenantProperties.GroupBy(x => x.TenantId)
                .ToDictionary(g => g.Key, g => g.First().PropertyName);
            ViewBag.Properties = await _boma.Properties.Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.Name).ToListAsync();
            ViewBag.UnitTypes = await _boma.UnitTypes.Where(t => t.CompanyId == companyId && (propertyId == null || _boma.Units.Any(u => u.UnitTypeId == t.Id && u.PropertyId == propertyId))).OrderBy(t => t.Name).ToListAsync();
            ViewBag.TotalCount = total;
            ViewBag.Page = page;
            ViewBag.Filter = new { q, propertyId, unitTypeId, status, allocated, arrears, endFrom, endTo, page, sort, total };

            return View(tenants);
        }

        [HttpGet]
        public async Task<IActionResult> Suggest(string? q)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return Json(Array.Empty<object>());

            var term = q.Trim().ToLower();
            var matches = await _boma.Tenants.AsNoTracking()
                .Where(t => t.CompanyId == companyId &&
                    (t.Name.ToLower().Contains(term) || (t.Phone ?? "").Contains(term) || (t.NationalId ?? "").ToLower().Contains(term) ||
                     _boma.Leases.Any(l => l.TenantId == t.Id &&
                         (l.Unit.UnitNumber.ToLower().Contains(term) || l.Unit.Property.Name.ToLower().Contains(term)))))
                .OrderBy(t => t.Name).Take(8)
                .Select(t => new { t.Id, t.Name, t.Phone, t.NationalId })
                .ToListAsync();
            var ids = matches.Select(t => t.Id).ToArray();
            var properties = await _boma.Leases.AsNoTracking()
                .Where(l => ids.Contains(l.TenantId))
                .OrderByDescending(l => l.IsActive).ThenByDescending(l => l.StartDate)
                .Select(l => new { l.TenantId, PropertyName = l.Unit.Property.Name })
                .ToListAsync();
            var propertyByTenant = properties.GroupBy(x => x.TenantId)
                .ToDictionary(g => g.Key, g => g.First().PropertyName);
            return Json(matches.Select(t => new
            {
                t.Id,
                t.Name,
                t.Phone,
                t.NationalId,
                Property = propertyByTenant.GetValueOrDefault(t.Id)
            }));
        }

        [HttpGet]
        public async Task<IActionResult> ExportCsv(string? q, int? propertyId, int? unitTypeId, string? status,
            string? allocated, string? arrears, DateTime? endFrom, DateTime? endTo, string? sort, CancellationToken ct)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var query = _boma.Tenants.AsNoTracking().Where(t => t.CompanyId == companyId);
            if (status == null)
                query = query.Where(t => !_boma.Leases.Any(l => l.TenantId == t.Id && !l.IsActive && l.Status == LeaseStatus.Ended)
                    || _boma.Leases.Any(l => l.TenantId == t.Id && l.IsActive));
            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim().ToLower();
                query = query.Where(t => t.Name.ToLower().Contains(term) || (t.Phone ?? "").Contains(term)
                    || (t.NationalId ?? "").ToLower().Contains(term)
                    || _boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.Property.CompanyId == companyId
                        && (l.Unit.UnitNumber.ToLower().Contains(term) || l.Unit.Property.Name.ToLower().Contains(term))));
            }
            if (propertyId != null) query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.PropertyId == propertyId && l.Unit.Property.CompanyId == companyId));
            if (unitTypeId != null) query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.UnitTypeId == unitTypeId && l.Unit.Property.CompanyId == companyId));
            if (status == "active") query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.Property.CompanyId == companyId && l.Status == LeaseStatus.Active));
            if (status == "notice") query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.Property.CompanyId == companyId && l.Status == LeaseStatus.NoticeGiven));
            if (status == "ended") query = query.Where(t => !_boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.Property.CompanyId == companyId && l.IsActive)
                && _boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.Property.CompanyId == companyId && l.Status == LeaseStatus.Ended));
            if (allocated == "yes") query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.Property.CompanyId == companyId && l.IsActive));
            if (allocated == "no") query = query.Where(t => !_boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.Property.CompanyId == companyId && l.IsActive));
            var owing = _boma.Invoices.Where(i => i.CompanyId == companyId && i.Status != InvoiceStatus.Void && i.TotalAmount > i.AmountPaid);
            var waterOwing = _boma.WaterBills.Where(b => b.CompanyId == companyId && b.Amount >
                (b.Allocations.Where(a => a.Payment.Status == PaymentStatus.Posted).Sum(a => (decimal?)a.Amount) ?? 0m));
            if (arrears == "yes") query = query.Where(t => owing.Any(i => i.Lease.TenantId == t.Id) || waterOwing.Any(b => b.Lease.TenantId == t.Id));
            if (arrears == "no") query = query.Where(t => !owing.Any(i => i.Lease.TenantId == t.Id) && !waterOwing.Any(b => b.Lease.TenantId == t.Id));
            if (endFrom != null) query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.Property.CompanyId == companyId && l.EndDate >= endFrom));
            if (endTo != null) query = query.Where(t => _boma.Leases.Any(l => l.TenantId == t.Id && l.Unit.Property.CompanyId == companyId && l.EndDate < endTo.Value.Date.AddDays(1)));
            var tenants = await (sort == "desc" ? query.OrderByDescending(t => t.Name) : query.OrderBy(t => t.Name)).ToListAsync(ct);
            var ids = tenants.Select(t => t.Id).ToList();
            var leases = await _boma.Leases.AsNoTracking()
                .Include(l => l.Unit).ThenInclude(u => u.Property)
                .Include(l => l.Unit).ThenInclude(u => u.UnitType)
                .Where(l => ids.Contains(l.TenantId) && l.Unit.Property.CompanyId == companyId)
                .OrderByDescending(l => l.IsActive).ThenByDescending(l => l.StartDate).ToListAsync(ct);
            var balances = await _boma.Invoices.AsNoTracking()
                .Where(i => i.CompanyId == companyId && i.Status != InvoiceStatus.Void && ids.Contains(i.Lease.TenantId))
                .GroupBy(i => i.Lease.TenantId)
                .Select(g => new { TenantId = g.Key, Balance = g.Sum(i => i.TotalAmount - i.AmountPaid) })
                .ToDictionaryAsync(x => x.TenantId, x => x.Balance, ct);
            var leaseByTenant = leases.GroupBy(l => l.TenantId).ToDictionary(g => g.Key, g => g.First());
            var bytes = BomaExcelCsv.Create(
                new[] { "Tenant", "Phone", "Email", "National ID", "Emergency contact", "Allocation", "Property", "Unit", "House type", "Lease status", "Lease end", "Arrears balance", "Added by" },
                tenants.Select(t =>
                {
                    leaseByTenant.TryGetValue(t.Id, out var lease);
                    return (IEnumerable<object?>)new object?[] { t.Name, t.Phone, t.Email, t.NationalId, t.EmergencyContact,
                        lease?.IsActive == true ? "Allocated" : "Not allocated", lease?.Unit.Property.Name, lease?.Unit.UnitNumber,
                        lease?.Unit.UnitType.Name, lease?.Status.ToString(), lease?.EndDate, balances.GetValueOrDefault(t.Id), t.CreatedByName ?? "Historical record" };
                }));
            return File(bytes, "text/csv; charset=utf-8", $"tenants-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        [HttpGet]
        public IActionResult Create()
        {
            return View(new BomaTenant());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(BomaTenant model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            if (!ModelState.IsValid) return View(model);

            model.CompanyId = companyId.Value;
            model.CreatedAtUtc = DateTime.UtcNow;
            model.CreatedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            model.CreatedByName = User.FindFirstValue(ClaimTypes.GivenName) ?? User.Identity?.Name;
            _boma.Tenants.Add(model);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Added tenant '{model.Name}'.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var tenant = await _boma.Tenants
                .FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId);

            if (tenant == null) return NotFound();

            return View(tenant);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(BomaTenant model)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var tenant = await _boma.Tenants
                .FirstOrDefaultAsync(t => t.Id == model.Id && t.CompanyId == companyId);

            if (tenant == null) return NotFound();

            if (!ModelState.IsValid) return View(model);

            tenant.Name = model.Name;
            tenant.Phone = model.Phone;
            tenant.Email = model.Email;
            tenant.NationalId = model.NationalId;
            tenant.EmergencyContact = model.EmergencyContact;

            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Updated '{tenant.Name}'.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [Authorize(Roles = AppRoles.Owner)]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Invite(int id)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var tenant = await _boma.Tenants
                .FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId);
            if (tenant == null) return NotFound();
            if (string.IsNullOrWhiteSpace(tenant.Email))
            {
                TempData["StatusMessage"] = "Add an email address to this tenant before sending an invitation.";
                return RedirectToAction(nameof(Index));
            }

            var existingLink = await _userManager.Users
                .FirstOrDefaultAsync(u => u.TenantId == tenant.Id);
            ApplicationUser user;
            if (existingLink != null)
            {
                if (!string.Equals(existingLink.Email, tenant.Email, StringComparison.OrdinalIgnoreCase))
                {
                    TempData["StatusMessage"] = "This tenant already has an account with a different email. Update the account email before resending.";
                    return RedirectToAction(nameof(Index));
                }
                user = existingLink;
            }
            else
            {
                if (await _userManager.FindByEmailAsync(tenant.Email.Trim()) != null)
                {
                    TempData["StatusMessage"] = "That email already belongs to another Boma Fiti account.";
                    return RedirectToAction(nameof(Index));
                }

                var randomPassword = "Boma-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)) + "a7!";
                user = new ApplicationUser
                {
                    UserName = tenant.Email.Trim(),
                    Email = tenant.Email.Trim(),
                    FullName = tenant.Name,
                    CompanyId = tenant.CompanyId,
                    TenantId = tenant.Id,
                    EmailConfirmed = true
                };

                var created = await _userManager.CreateAsync(user, randomPassword);
                if (!created.Succeeded)
                {
                    TempData["StatusMessage"] = "We could not create the tenant portal account. Check the email and try again.";
                    return RedirectToAction(nameof(Index));
                }

                var roleResult = await _userManager.AddToRoleAsync(user, AppRoles.Tenant);
                if (!roleResult.Succeeded)
                {
                    await _userManager.DeleteAsync(user);
                    TempData["StatusMessage"] = "We could not assign tenant portal access. Please try again.";
                    return RedirectToAction(nameof(Index));
                }
            }

            var token = await _userManager.GeneratePasswordResetTokenAsync(user);
            var baseUrl = (_configuration["AppBaseUrl"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/');
            var resetUrl = $"{baseUrl}/account/reset-password?userId={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(token)}";
            var template = EmailTemplates.TenantInvitation(tenant.Name, resetUrl);
            var sent = await _emailSender.SendAsync(tenant.Email, tenant.Name,
                template.Subject, template.Html, template.PlainText);

            TempData["StatusMessage"] = sent
                ? $"An invitation was sent to {tenant.Email}. They can set a password from the link in that email."
                : "The portal account is ready, but the invitation email could not be sent. Check email settings and resend.";
            return RedirectToAction(nameof(Index));
        }
    }
}

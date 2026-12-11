using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using BomaFiti.Models;

namespace BomaFiti.Areas.Tenant.Controllers;

[Area("Tenant")]
[Authorize(Roles = AppRoles.Tenant)]
public sealed class PortalController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly BomaDbContext _boma;

    public PortalController(UserManager<ApplicationUser> userManager, BomaDbContext boma)
    {
        _userManager = userManager;
        _boma = boma;
    }

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user?.TenantId is not int tenantId || user.CompanyId is not int companyId)
            return Forbid();

        var tenant = await _boma.Tenants.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.CompanyId == companyId, cancellationToken);
        if (tenant == null) return Forbid();

        var lease = await _boma.Leases.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.Unit.Property.CompanyId == companyId && l.IsActive)
            .OrderByDescending(l => l.StartDate)
            .Select(l => new { l.Unit.Property.Name, l.Unit.UnitNumber })
            .FirstOrDefaultAsync(cancellationToken);

        var invoices = await _boma.Invoices.AsNoTracking()
            .Where(i => i.CompanyId == companyId && i.Lease.TenantId == tenantId && i.Status != InvoiceStatus.Void)
            .OrderByDescending(i => i.PeriodEnd)
            .Select(i => new TenantInvoiceRow(i.InvoiceNumber, i.DueDate, i.TotalAmount, i.AmountPaid, i.Status.ToString()))
            .ToListAsync(cancellationToken);

        var payments = await _boma.Payments.AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.Lease != null && p.Lease.TenantId == tenantId && p.Status == PaymentStatus.Posted)
            .OrderByDescending(p => p.ReceivedDate)
            .Select(p => new TenantPaymentRow(p.ReceiptNumber, p.ReceivedDate, p.Amount, p.Method.ToString()))
            .ToListAsync(cancellationToken);

        var unappliedCredits = await _boma.Payments.AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.Lease != null && p.Lease.TenantId == tenantId && p.Status == PaymentStatus.Posted)
            .Select(p => p.Amount - (p.Allocations.Select(a => (decimal?)a.Amount).Sum() ?? 0m))
            .SumAsync(cancellationToken);

        return View(new TenantPortalViewModel
        {
            TenantName = tenant.Name,
            PropertyName = lease?.Name,
            UnitNumber = lease?.UnitNumber,
            CurrentBalance = invoices.Sum(i => i.TotalAmount - i.AmountPaid) - unappliedCredits,
            Invoices = invoices,
            Payments = payments
        });
    }
}

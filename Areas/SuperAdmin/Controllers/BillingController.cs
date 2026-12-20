using System;
using System.Linq;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Data.Seed;
using BomaFiti.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Trustline.Boma.Data;
using Trustline.Boma.Models;

namespace BomaFiti.Areas.SuperAdmin.Controllers;

[Area("SuperAdmin")]
[Authorize(Policy = "AreaAccess:console:billing")]
public sealed class BillingController : Controller
{
    private readonly BomaPlatformDbContext _platform;
    private readonly BomaDbContext _boma;

    public BillingController(BomaPlatformDbContext platform, BomaDbContext boma)
    {
        _platform = platform;
        _boma = boma;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var periodStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var nextPeriodStart = periodStart.AddMonths(1);

        var companies = await _platform.Companies.AsNoTracking()
            .Where(company => company.Slug != DbSeeder.BomaPlatformCompanySlug)
            .Include(company => company.Subscription)
            .OrderBy(company => company.Name)
            .ToListAsync();
        var companyIds = companies.Select(company => company.Id).ToArray();

        var propertyCounts = await _boma.Properties.AsNoTracking()
            .Where(property => property.IsActive && companyIds.Contains(property.CompanyId))
            .GroupBy(property => property.CompanyId)
            .Select(group => new { CompanyId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.CompanyId, item => item.Count);

        // Every unit in an active property is billable in PerUnit mode by default,
        // whether occupied, vacant, or temporarily under maintenance.
        var unitStats = await _boma.Units.AsNoTracking()
            .Where(unit => unit.Property.IsActive && companyIds.Contains(unit.Property.CompanyId))
            .GroupBy(unit => unit.Property.CompanyId)
            .Select(group => new
            {
                CompanyId = group.Key,
                Count = group.Count(),
                Occupied = group.Count(unit => unit.Status == UnitStatus.Occupied)
            })
            .ToDictionaryAsync(item => item.CompanyId);

        // Count only rent actually allocated to an invoice. Pro-rate each
        // allocation against that invoice's rent component so water/utilities
        // and other charges are not treated as collected rent.
        var collections = await _boma.PaymentAllocations.AsNoTracking()
            .Where(allocation => allocation.Payment.Status == PaymentStatus.Posted &&
                allocation.Payment.ReceivedDate >= periodStart && allocation.Payment.ReceivedDate < nextPeriodStart &&
                companyIds.Contains(allocation.Payment.CompanyId) && allocation.Invoice != null && allocation.Invoice.TotalAmount > 0m &&
                allocation.Invoice.Status != InvoiceStatus.Void)
            .GroupBy(allocation => allocation.Payment.CompanyId)
            .Select(group => new
            {
                CompanyId = group.Key,
                Amount = group.Sum(allocation => allocation.Amount * allocation.Invoice!.RentAmount / allocation.Invoice.TotalAmount)
            })
            .ToDictionaryAsync(item => item.CompanyId, item => item.Amount);

        var invoices = await _platform.CompanySubscriptionInvoices.AsNoTracking()
            .Where(invoice => companyIds.Contains(invoice.CompanyId))
            .OrderByDescending(invoice => invoice.PeriodEndUtc)
            .ToListAsync();
        var invoicesByCompany = invoices.GroupBy(invoice => invoice.CompanyId)
            .ToDictionary(group => group.Key, group => group.ToList());

        var rows = companies.Select(company =>
        {
            var subscription = company.Subscription;
            var propertyCount = propertyCounts.GetValueOrDefault(company.Id);
            var units = unitStats.GetValueOrDefault(company.Id);
            var collected = collections.GetValueOrDefault(company.Id);
            invoicesByCompany.TryGetValue(company.Id, out var companyInvoices);
            var invoiceRows = companyInvoices ?? new System.Collections.Generic.List<CompanySubscriptionInvoice>();
            var latestInvoice = invoiceRows.FirstOrDefault();
            var outstanding = invoiceRows.Sum(invoice => Math.Max(0m, invoice.Amount - invoice.AmountPaid));
            var openInvoice = invoiceRows.Where(invoice => invoice.Amount > invoice.AmountPaid)
                .OrderBy(invoice => invoice.DueAtUtc).FirstOrDefault();
            var invoiceStatus = latestInvoice == null ? "Not invoiced" :
                invoiceRows.Any(invoice => invoice.Amount > invoice.AmountPaid && invoice.DueAtUtc < DateTime.UtcNow) ? "Overdue" :
                outstanding > 0m && invoiceRows.Any(invoice => invoice.AmountPaid > 0m && invoice.AmountPaid < invoice.Amount) ? "Partially paid" :
                outstanding > 0m ? "Unpaid" : "Paid";
            var active = company.IsActive && subscription?.IsActive == true;
            var charge = !active || subscription == null ? 0m : subscription.BillingMode switch
            {
                SubscriptionBillingMode.FixedMonthly => subscription.Rate,
                SubscriptionBillingMode.PerProperty => subscription.Rate * propertyCount,
                SubscriptionBillingMode.PerUnit => subscription.Rate * (units?.Count ?? 0),
                SubscriptionBillingMode.PercentageOfCollectedRent => decimal.Round(collected * subscription.Rate / 100m, 2),
                _ => 0m
            };

            return new CompanyBillingItemViewModel
            {
                CompanyId = company.Id,
                CompanyName = company.Name,
                CompanyIsActive = company.IsActive,
                HasSubscription = subscription != null,
                SubscriptionIsActive = subscription?.IsActive == true,
                BillingMode = subscription?.BillingMode,
                Rate = subscription?.Rate ?? 0m,
                ActiveProperties = propertyCount,
                Units = units?.Count ?? 0,
                OccupiedUnits = units?.Occupied ?? 0,
                CollectedRentThisMonth = collected,
                ChargeThisMonth = charge,
                ChargeLabel = subscription?.BillingMode == SubscriptionBillingMode.PercentageOfCollectedRent
                    ? "Estimated current month"
                    : $"Estimated per {subscription?.BillingCycleMonths ?? 1}-month cycle",
                InvoiceStatus = invoiceStatus,
                BillingCycleMonths = subscription?.BillingCycleMonths ?? 1,
                AutomaticBillingEnabled = subscription?.AutomaticBillingEnabled == true,
                NextBillingAtUtc = subscription?.NextBillingAtUtc,
                OutstandingSubscriptionBalance = outstanding,
                LatestInvoiceId = openInvoice?.Id,
                IsDisconnected = subscription?.AutoDisconnectedAtUtc != null
            };
        }).ToList();

        var model = new CompanyBillingIndexViewModel
        {
            PeriodStartUtc = periodStart,
            TotalCompanies = companies.Count,
            ConfiguredCompanies = rows.Count(row => row.HasSubscription),
            FixedChargesThisMonth = rows.Where(row => row.BillingMode != SubscriptionBillingMode.PercentageOfCollectedRent)
                .Sum(row => row.ChargeThisMonth),
            RevenueShareAccruedThisMonth = rows.Where(row => row.BillingMode == SubscriptionBillingMode.PercentageOfCollectedRent)
                .Sum(row => row.ChargeThisMonth),
            SubscriptionBalanceDue = rows.Sum(row => row.OutstandingSubscriptionBalance),
            PaidCompanies = rows.Count(row => row.InvoiceStatus == "Paid"),
            PartiallyPaidCompanies = rows.Count(row => row.InvoiceStatus == "Partially paid"),
            OverdueCompanies = rows.Count(row => row.InvoiceStatus == "Overdue"),
            DisconnectedCompanies = rows.Count(row => row.IsDisconnected),
            UnpaidCompanies = rows.Count(row => row.InvoiceStatus == "Unpaid"),
            Companies = rows
        };

        return View(model);
    }

    [HttpGet]
    [Authorize(Roles = AppRoles.SuperAdmin)]
    public async Task<IActionResult> Edit(int companyId)
    {
        var company = await FindLandlordCompany(companyId);
        if (company == null) return NotFound();

        var subscription = await _platform.CompanySubscriptions.AsNoTracking()
            .FirstOrDefaultAsync(item => item.CompanyId == companyId);

        return View(new CompanyBillingSettingsViewModel
        {
            CompanyId = company.Id,
            CompanyName = company.Name,
            CompanyIsActive = company.IsActive,
            HasSubscription = subscription != null,
            BillingMode = subscription?.BillingMode ?? SubscriptionBillingMode.FixedMonthly,
            Rate = subscription?.Rate ?? 0m,
            IsActive = subscription?.IsActive ?? true,
            Notes = subscription?.Notes,
            BillingCycleMonths = subscription?.BillingCycleMonths ?? 1,
            AutomaticBillingEnabled = subscription?.AutomaticBillingEnabled ?? false,
            AutoDisconnectEnabled = subscription?.AutoDisconnectEnabled ?? false,
            DisconnectAfterUnpaidMonths = subscription?.DisconnectAfterUnpaidMonths ?? 2,
            NextBillingAtUtc = subscription?.NextBillingAtUtc
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = AppRoles.SuperAdmin)]
    public async Task<IActionResult> Edit(CompanyBillingSettingsViewModel model)
    {
        var company = await FindLandlordCompany(model.CompanyId);
        if (company == null) return NotFound();

        model.CompanyName = company.Name;
        model.CompanyIsActive = company.IsActive;
        model.HasSubscription = await _platform.CompanySubscriptions.AnyAsync(item => item.CompanyId == model.CompanyId);

        if (model.BillingMode == SubscriptionBillingMode.PercentageOfCollectedRent && model.Rate > 100m)
            ModelState.AddModelError(nameof(model.Rate), "The rent collection percentage must be between 0 and 100.");
        if (model.BillingCycleMonths is not (1 or 2 or 3 or 6 or 12))
            ModelState.AddModelError(nameof(model.BillingCycleMonths), "Choose a cycle of 1, 2, 3, 6 or 12 months.");

        if (!ModelState.IsValid) return View(model);

        var subscription = await _platform.CompanySubscriptions
            .FirstOrDefaultAsync(item => item.CompanyId == model.CompanyId);
        if (subscription == null)
        {
            subscription = new CompanySubscription
            {
                CompanyId = company.Id,
                CreatedAtUtc = DateTime.UtcNow,
                EffectiveFromUtc = DateTime.UtcNow
            };
            _platform.CompanySubscriptions.Add(subscription);
        }

        subscription.BillingMode = model.BillingMode;
        subscription.Rate = model.Rate;
        subscription.IsActive = model.IsActive;
        var cycleChanged = subscription.BillingCycleMonths != model.BillingCycleMonths;
        if (!model.AutomaticBillingEnabled)
            subscription.NextBillingAtUtc = null;
        else if (!subscription.AutomaticBillingEnabled || cycleChanged || subscription.NextBillingAtUtc == null)
            subscription.NextBillingAtUtc = DateTime.UtcNow.AddMonths(model.BillingCycleMonths);
        subscription.BillingCycleMonths = model.BillingCycleMonths;
        subscription.AutomaticBillingEnabled = model.AutomaticBillingEnabled;
        subscription.AutoDisconnectEnabled = model.AutoDisconnectEnabled;
        subscription.DisconnectAfterUnpaidMonths = model.DisconnectAfterUnpaidMonths;
        subscription.Notes = string.IsNullOrWhiteSpace(model.Notes) ? null : model.Notes.Trim();
        subscription.UpdatedAtUtc = DateTime.UtcNow;
        await _platform.SaveChangesAsync();

        TempData["StatusMessage"] = $"Subscription billing saved for {company.Name}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = AppRoles.SuperAdmin)]
    public async Task<IActionResult> RecordPayment(int invoiceId)
    {
        var invoice = await _platform.CompanySubscriptionInvoices.AsNoTracking()
            .Include(item => item.Subscription).ThenInclude(item => item.Company)
            .SingleOrDefaultAsync(item => item.Id == invoiceId);
        if (invoice == null) return NotFound();
        return View(new RecordSubscriptionPaymentViewModel
        {
            InvoiceId = invoice.Id,
            CompanyName = invoice.Subscription.Company.Name,
            InvoiceAmount = invoice.Amount,
            AmountPaid = invoice.AmountPaid,
            Amount = invoice.Amount - invoice.AmountPaid
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = AppRoles.SuperAdmin)]
    public async Task<IActionResult> RecordPayment(RecordSubscriptionPaymentViewModel model)
    {
        var invoice = await _platform.CompanySubscriptionInvoices
            .Include(item => item.Subscription).ThenInclude(item => item.Company)
            .SingleOrDefaultAsync(item => item.Id == model.InvoiceId);
        if (invoice == null) return NotFound();

        model.CompanyName = invoice.Subscription.Company.Name;
        model.InvoiceAmount = invoice.Amount;
        model.AmountPaid = invoice.AmountPaid;
        if (model.Amount > invoice.Amount - invoice.AmountPaid)
            ModelState.AddModelError(nameof(model.Amount), "Payment cannot exceed the outstanding invoice balance.");
        if (!ModelState.IsValid) return View(model);

        _platform.CompanySubscriptionPayments.Add(new CompanySubscriptionPayment
        {
            InvoiceId = invoice.Id,
            Amount = model.Amount,
            PaidAtUtc = DateTime.UtcNow,
            Reference = string.IsNullOrWhiteSpace(model.Reference) ? null : model.Reference.Trim(),
            Notes = string.IsNullOrWhiteSpace(model.Notes) ? null : model.Notes.Trim(),
            RecordedByUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
        });
        invoice.AmountPaid += model.Amount;

        var subscription = invoice.Subscription;
        if (invoice.AmountPaid >= invoice.Amount && subscription.AutoDisconnectedAtUtc != null)
        {
            var stillOwed = await _platform.CompanySubscriptionInvoices.AnyAsync(other =>
                other.CompanySubscriptionId == subscription.Id && other.Amount > other.AmountPaid);
            if (!stillOwed)
            {
                subscription.Company.IsActive = true;
                subscription.Company.AccountStatus = CompanyAccountStatus.Active;
                subscription.Company.AccountStatusReason = null;
                subscription.Company.AccountStatusChangedAtUtc = DateTime.UtcNow;
                subscription.AutoDisconnectedAtUtc = null;
            }
        }

        await _platform.SaveChangesAsync();
        TempData["StatusMessage"] = $"Recorded KES {model.Amount:N2} from {model.CompanyName}.";
        return RedirectToAction(nameof(Index));
    }

    private Task<Company?> FindLandlordCompany(int companyId) => _platform.Companies
        .FirstOrDefaultAsync(company => company.Id == companyId &&
            company.Slug != DbSeeder.BomaPlatformCompanySlug);
}

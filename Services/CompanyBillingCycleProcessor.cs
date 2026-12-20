using BomaFiti.Data;
using BomaFiti.Models;
using Microsoft.EntityFrameworkCore;
using Trustline.Boma.Data;
using Trustline.Boma.Models;

namespace BomaFiti.Services;

public interface ICompanyBillingCycleProcessor
{
    Task ProcessAsync(CancellationToken cancellationToken);
}

/// <summary>Creates due subscription invoices and applies each company's configured non-payment rule.</summary>
public sealed class CompanyBillingCycleProcessor : ICompanyBillingCycleProcessor
{
    private readonly BomaPlatformDbContext _platform;
    private readonly BomaDbContext _boma;

    public CompanyBillingCycleProcessor(BomaPlatformDbContext platform, BomaDbContext boma)
    {
        _platform = platform;
        _boma = boma;
    }

    public async Task ProcessAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var dueSubscriptions = await _platform.CompanySubscriptions
            .Include(subscription => subscription.Company)
            .Where(subscription => subscription.IsActive && subscription.AutomaticBillingEnabled &&
                subscription.NextBillingAtUtc != null && subscription.NextBillingAtUtc <= now)
            .OrderBy(subscription => subscription.NextBillingAtUtc)
            .ToListAsync(cancellationToken);

        foreach (var subscription in dueSubscriptions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var periodEnd = subscription.NextBillingAtUtc!.Value;
            var periodStart = periodEnd.AddMonths(-subscription.BillingCycleMonths);
            var amount = await CalculateChargeAsync(subscription, periodStart, periodEnd, cancellationToken);
            var invoice = new CompanySubscriptionInvoice
            {
                CompanySubscriptionId = subscription.Id,
                CompanyId = subscription.CompanyId,
                PeriodStartUtc = periodStart,
                PeriodEndUtc = periodEnd,
                IssuedAtUtc = now,
                DueAtUtc = periodEnd.AddDays(14),
                Amount = amount
            };
            _platform.CompanySubscriptionInvoices.Add(invoice);
            subscription.NextBillingAtUtc = periodEnd.AddMonths(subscription.BillingCycleMonths);
        }

        await _platform.SaveChangesAsync(cancellationToken);

        var disconnectable = await _platform.CompanySubscriptions
            .Include(subscription => subscription.Company)
            .Where(subscription => subscription.IsActive && subscription.AutoDisconnectEnabled &&
                subscription.Company.IsActive && subscription.AutoDisconnectedAtUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var subscription in disconnectable)
        {
            var cutoff = now.AddMonths(-subscription.DisconnectAfterUnpaidMonths);
            var hasLongOverdue = await _platform.CompanySubscriptionInvoices.AnyAsync(invoice =>
                invoice.CompanySubscriptionId == subscription.Id && invoice.Amount > invoice.AmountPaid &&
                invoice.DueAtUtc <= cutoff, cancellationToken);
            if (!hasLongOverdue) continue;
            subscription.Company.IsActive = false;
            subscription.Company.AccountStatus = CompanyAccountStatus.Suspended;
            subscription.Company.AccountStatusReason = "Automatically suspended for unpaid subscription invoices.";
            subscription.Company.AccountStatusChangedAtUtc = now;
            subscription.AutoDisconnectedAtUtc = now;
        }

        if (_platform.ChangeTracker.HasChanges())
            await _platform.SaveChangesAsync(cancellationToken);
    }

    private async Task<decimal> CalculateChargeAsync(CompanySubscription subscription, DateTime start, DateTime end, CancellationToken ct)
    {
        var months = subscription.BillingCycleMonths;
        var amount = subscription.BillingMode switch
        {
            SubscriptionBillingMode.FixedMonthly => subscription.Rate * months,
            SubscriptionBillingMode.PerProperty => subscription.Rate * months * await _boma.Properties.CountAsync(
                property => property.CompanyId == subscription.CompanyId && property.IsActive, ct),
            SubscriptionBillingMode.PerUnit => subscription.Rate * months * await _boma.Units.CountAsync(
                unit => unit.Property.CompanyId == subscription.CompanyId && unit.Property.IsActive, ct),
            SubscriptionBillingMode.PercentageOfCollectedRent => await CollectedRentAsync(subscription.CompanyId, start, end, ct) * subscription.Rate / 100m,
            _ => 0m
        };
        return decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
    }

    private Task<decimal> CollectedRentAsync(int companyId, DateTime start, DateTime end, CancellationToken ct) =>
        _boma.PaymentAllocations.AsNoTracking()
            .Where(allocation => allocation.Payment.CompanyId == companyId && allocation.Payment.Status == PaymentStatus.Posted &&
                allocation.Payment.ReceivedDate >= start && allocation.Payment.ReceivedDate < end &&
                allocation.Invoice != null && allocation.Invoice.TotalAmount > 0m && allocation.Invoice.Status != InvoiceStatus.Void)
            .SumAsync(allocation => allocation.Amount * allocation.Invoice!.RentAmount / allocation.Invoice.TotalAmount, ct);
}

public sealed class CompanyBillingCycleWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<CompanyBillingCycleWorker> _logger;

    public CompanyBillingCycleWorker(IServiceScopeFactory scopeFactory, ILogger<CompanyBillingCycleWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<ICompanyBillingCycleProcessor>();
                await processor.ProcessAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception)
            {
                _logger.LogError(exception, "BomaFiti subscription billing cycle processing failed.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

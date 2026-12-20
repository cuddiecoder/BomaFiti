using Microsoft.EntityFrameworkCore;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;

namespace Trustline.Boma.Services
{
    public enum InvoiceBuildStatus { Created, Skipped, Failed }

    public record InvoiceBuildResult(
        int LeaseId,
        string TenantName,
        InvoiceBuildStatus Status,
        string Message,
        int? InvoiceId = null,
        string? InvoiceNumber = null);

    public interface IInvoiceGenerator
    {
        Task<BomaCompanySettings> GetSettingsAsync(int companyId, CancellationToken ct = default);

        Task<InvoiceBuildResult> GenerateForLeaseAsync(
            int companyId, int leaseId, DateTime period, string? userId, CancellationToken ct = default,
            DateTime? waterUsageMonth = null);
    }

    /// <summary>
    /// Builds one invoice per lease per month. Invoices are issued on the 1st:
    /// rent is for the month being billed (in advance). Water, recurring
    /// charges and pending mid-month charges are added in later steps, at the
    /// marked places below.
    /// </summary>
    public class InvoiceGenerator : IInvoiceGenerator
    {
        private readonly BomaDbContext _db;

        public InvoiceGenerator(BomaDbContext db)
        {
            _db = db;
        }

        public static DateTime FirstOfMonth(DateTime d) =>
            new DateTime(d.Year, d.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        public async Task<BomaCompanySettings> GetSettingsAsync(int companyId, CancellationToken ct = default)
        {
            var row = await _db.CompanySettings.AsNoTracking()
                .FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);

            // No row yet means the defaults on the entity apply.
            return row ?? new BomaCompanySettings { CompanyId = companyId };
        }

        public async Task<InvoiceBuildResult> GenerateForLeaseAsync(
            int companyId, int leaseId, DateTime period, string? userId, CancellationToken ct = default,
            DateTime? waterUsageMonth = null)
        {
            // A clean slate: nothing left tracked from an earlier lease or a failed save.
            _db.ChangeTracker.Clear();

            var lease = await _db.Leases
                .Include(l => l.Tenant)
                .Include(l => l.Unit).ThenInclude(u => u.UnitType)
                .Include(l => l.Unit).ThenInclude(u => u.Property)
                .FirstOrDefaultAsync(l => l.Id == leaseId && l.Unit.Property.CompanyId == companyId, ct);

            if (lease == null)
            {
                return new InvoiceBuildResult(leaseId, "", InvoiceBuildStatus.Failed, "Lease not found.");
            }

            var tenant = lease.Tenant.Name;
            InvoiceBuildResult Skip(string why) => new(leaseId, tenant, InvoiceBuildStatus.Skipped, why);
            InvoiceBuildResult Fail(string why) => new(leaseId, tenant, InvoiceBuildStatus.Failed, why);

            if (!lease.IsActive)
            {
                return Skip("This lease has ended. Final invoices are added in a later step.");
            }

            var today = DateTime.UtcNow.Date;
            var periodStart = FirstOfMonth(period);
            var periodEnd = periodStart.AddMonths(1).AddDays(-1);
            var monthName = periodStart.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

            var currentMonth = FirstOfMonth(today);
            if (periodStart > currentMonth)
            {
                return Skip($"Invoices cannot be generated for future months. The current billing month is {currentMonth:MMMM yyyy}.");
            }

            var laterInvoiceMonth = await _db.Invoices.AsNoTracking()
                .Where(i => i.CompanyId == companyId && i.LeaseId == lease.Id &&
                    i.Status != InvoiceStatus.Void && i.PeriodStart > periodStart)
                .OrderBy(i => i.PeriodStart)
                .Select(i => (DateTime?)i.PeriodStart)
                .FirstOrDefaultAsync(ct);
            if (laterInvoiceMonth.HasValue)
            {
                return Skip($"Cannot generate {monthName}; an invoice already exists for a later month ({laterInvoiceMonth.Value:MMMM yyyy}).");
            }

            if (lease.StartDate.Date > periodEnd)
            {
                return Skip($"The lease starts after {monthName}.");
            }

            // One invoice per tenant per month. Checked against the tenant, not only this
            // lease, so a tenant can never be billed twice for the same month.
            var existing = await _db.Invoices.AsNoTracking()
                .Where(i => i.CompanyId == companyId && i.PeriodStart == periodStart
                         && i.Status != InvoiceStatus.Void
                         && (i.LeaseId == lease.Id || i.Lease.TenantId == lease.TenantId || i.Lease.UnitId == lease.UnitId))
                .Select(i => i.InvoiceNumber)
                .FirstOrDefaultAsync(ct);

            if (existing != null)
            {
                return Skip($"Already invoiced for {monthName} ({existing}).");
            }

            decimal water = 0;
            decimal extras = 0;
            var lines = new List<InvoiceLine>();
            var sort = 0;

            // --- RENT: in advance, for the month being billed. A snapshot of the
            // --- rent today, so a later rent change never alters this invoice.
            var rent = lease.BillRent ? lease.Unit.MonthlyRentOverride ?? lease.Unit.UnitType.DefaultRent : 0m;
            if (lease.BillRent) lines.Add(new InvoiceLine
            {
                LineType = InvoiceLineType.Rent,
                Description = $"Rent for {monthName}",
                Quantity = 1,
                UnitPrice = rent,
                Amount = rent,
                SortOrder = sort++
            });

            // January usage is billed on February's rent invoice. We use one
            // month key, one property rate, and retain the calculation snapshot.
            var unitId = lease.UnitId;
            DateTime? usageMonth = lease.BillWater ? waterUsageMonth == null
                ? WaterBillingRules.UsageMonth(periodStart)
                : FirstOfMonth(waterUsageMonth.Value) : null;
            WaterMeterReading? reading = null;
            WaterBill? separateWaterBill = null;
            var estimated = false;
            decimal used = 0;
            decimal previousReading = 0;
            decimal currentReading = 0;
            decimal? rate = null;
            if (lease.BillWater)
            {
                var billedUsageMonth = usageMonth!.Value;
                reading = await _db.WaterMeterReadings
                    .Where(r => r.UnitId == unitId && (r.MonthStart == billedUsageMonth
                        || (r.MonthStart == null && r.ReadingDate >= billedUsageMonth && r.ReadingDate < periodStart)))
                    .OrderByDescending(r => r.ReadingDate).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct);
                if (reading?.InvoiceId != null)
                    return Skip($"The {billedUsageMonth:MMMM yyyy} water reading has already been billed on another invoice.");
                separateWaterBill = reading == null ? null : await _db.WaterBills
                    .Include(b => b.Allocations).ThenInclude(a => a.Payment)
                    .FirstOrDefaultAsync(b => b.ReadingId == reading.Id && b.CompanyId == companyId, ct);
                estimated = reading == null;
                if (reading != null)
                {
                    if (reading.IsFlagged) return Fail($"The {billedUsageMonth:MMMM yyyy} water reading is held for review.");
                    used = reading.UnitsConsumed;
                    previousReading = reading.PreviousReading;
                    currentReading = reading.CurrentReading;
                }
                else
                {
                    var historyRows = await _db.WaterMeterReadings.AsNoTracking()
                        .Where(r => r.UnitId == unitId && (r.MonthStart == null ? r.ReadingDate < billedUsageMonth : r.MonthStart < billedUsageMonth))
                        .OrderByDescending(r => r.MonthStart ?? r.ReadingDate)
                        .Take(100).Select(r => new { Month = r.MonthStart ?? new DateTime(r.ReadingDate.Year, r.ReadingDate.Month, 1), r.UnitsConsumed }).ToListAsync(ct);
                    var history = historyRows.GroupBy(r => r.Month).OrderByDescending(g => g.Key).Take(3)
                        .Select(g => g.OrderByDescending(r => r.Month).First().UnitsConsumed).ToList();
                    if (history.Count == 0)
                        return Fail($"Cannot issue {monthName}: no water reading history exists for unit {lease.Unit.UnitNumber}. Add a reading first.");
                    used = WaterBillingRules.AverageUse(history);
                    currentReading = used;
                }

                rate = separateWaterBill?.Rate ?? await _db.WaterRateSettings.AsNoTracking()
                    .Where(w => w.CompanyId == companyId
                             && (w.PropertyId == lease.Unit.PropertyId || w.PropertyId == null)
                             && w.EffectiveFrom <= billedUsageMonth.AddMonths(1).AddTicks(-1)
                             && (w.EffectiveTo == null || w.EffectiveTo > billedUsageMonth.AddMonths(1).AddTicks(-1)))
                    .OrderByDescending(w => w.PropertyId == lease.Unit.PropertyId)
                    .ThenByDescending(w => w.EffectiveFrom)
                    .Select(w => (decimal?)w.RatePerUnit).FirstOrDefaultAsync(ct);
                if (rate == null) return Fail($"No water rate is set for {lease.Unit.Property.Name} in {billedUsageMonth:MMMM yyyy}.");
                if (separateWaterBill == null)
                {
                    water = WaterBillingRules.Charge(used, rate.Value);
                    lines.Add(new InvoiceLine
                    {
                        LineType = InvoiceLineType.Water,
                        Description = estimated
                            ? $"Water estimate for {billedUsageMonth:MMMM yyyy} (average of recent use)"
                            : $"Water {previousReading:N2} to {currentReading:N2} for {billedUsageMonth:MMMM yyyy}",
                        Quantity = used, UnitPrice = rate.Value, Amount = water, SortOrder = sort++
                    });
                }
            }
            // --- RECURRING CHARGES: active assignments for this tenant or company.
            // Monthly assignments bill every invoice. Quarterly assignments bill
            // on the first month of each calendar quarter (Jan/Apr/Jul/Oct); a
            // per-assignment start date can refine that later.
            var recurring = await _db.ChargeTypeAssignments
                .Include(a => a.ChargeType)
                .Where(a => a.IsActive
                         && a.ChargeType.CompanyId == companyId
                         && (!a.EffectiveFrom.HasValue || a.EffectiveFrom.Value <= periodStart)
                         && (!a.EffectiveTo.HasValue || a.EffectiveTo.Value >= periodStart)
                         && (a.AppliesCompanyWide || a.LeaseId == lease.Id || a.UnitId == unitId || a.BlockId == lease.Unit.BlockId || a.PropertyId == lease.Unit.PropertyId))
                .OrderBy(a => a.Id)
                .ToListAsync(ct);

            foreach (var assignment in RecurringChargeRules.Resolve(recurring, lease.Unit.PropertyId,
                         lease.UnitId, lease.Id, lease.Unit.BlockId, periodStart))
            {
                if (assignment.IsExcluded) continue;
                if (assignment.Frequency == ChargeFrequency.OneOff) continue;
                if (assignment.Frequency == ChargeFrequency.Quarterly && periodStart.Month % 3 != 1) continue;
                if (assignment.Amount == 0) continue;

                var description = assignment.ChargeType.Name;
                if (assignment.Frequency == ChargeFrequency.Quarterly)
                {
                    description += $" (Q{((periodStart.Month - 1) / 3) + 1})";
                }

                extras += assignment.Amount;
                lines.Add(new InvoiceLine
                {
                    LineType = InvoiceLineType.RecurringCharge,
                    Description = description,
                    Quantity = 1,
                    UnitPrice = assignment.Amount,
                    Amount = assignment.Amount,
                    SortOrder = sort++
                });
            }

            // --- PENDING MID-MONTH CHARGES: everything added before this period
            // ended, including negative credits. They are marked Invoiced below.
            var pendingCharges = await _db.LeaseCharges
                .Where(c => c.LeaseId == lease.Id
                         && c.Status == LeaseChargeStatus.Pending
                         && c.InvoiceId == null
                         && c.ChargeDate <= periodEnd)
                .OrderBy(c => c.ChargeDate).ThenBy(c => c.Id)
                .ToListAsync(ct);

            foreach (var charge in pendingCharges)
            {
                extras += charge.Amount;
                lines.Add(new InvoiceLine
                {
                    LineType = InvoiceLineType.ExtraCharge,
                    Description = charge.Description,
                    Quantity = 1,
                    UnitPrice = charge.Amount,
                    Amount = charge.Amount,
                    SortOrder = sort++
                });
            }

            var total = rent + water + extras;
            if (total <= 0)
            {
                return Skip("The total is zero, so no invoice was created.");
            }

            // Due date: the company's rent due day in the billed month, but never
            // sooner than the minimum days to pay (matters for late-issued invoices).
            var settings = await GetSettingsAsync(companyId, ct);
            var earliest = today.AddDays(settings.MinimumDaysToPay);
            var dueDay = Math.Clamp(settings.RentDueDay, 1, 28);
            var dueDate = new DateTime(periodStart.Year, periodStart.Month, dueDay, 0, 0, 0, DateTimeKind.Utc);
            if (dueDate < earliest)
            {
                dueDate = earliest;
            }

            var invoice = new Invoice
            {
                CompanyId = companyId,
                LeaseId = lease.Id,
                InvoiceNumber = await NextNumberAsync(companyId, today, ct),
                PeriodStart = periodStart,
                PeriodEnd = periodEnd,
                IssuedDate = today,
                DueDate = dueDate,
                RentAmount = rent,
                WaterAmount = water,
                WaterPreviousReading = previousReading,
                WaterCurrentReading = currentReading,
                WaterUnits = used,
                WaterRate = rate ?? 0m,
                WaterUsageMonth = usageMonth,
                WaterBill = separateWaterBill,
                WaterEstimated = estimated,
                ChargesAmount = extras,
                TotalAmount = total,
                AmountPaid = 0,
                Status = InvoiceStatus.Issued,
                CreatedByUserId = userId,
                CreatedAtUtc = DateTime.UtcNow
            };

            foreach (var line in lines)
            {
                invoice.Lines.Add(line);
            }

            _db.Invoices.Add(invoice);

            // Every reading this invoice covered, including an opening or zero-use
            // reading, is marked billed so it is never picked up again.
            if (reading != null && separateWaterBill == null) reading.Invoice = invoice;

            // The mid-month charges are now on this invoice. Voiding the invoice
            // must clear these again and put them back to Pending.
            foreach (var charge in pendingCharges)
            {
                charge.Status = LeaseChargeStatus.Invoiced;
                charge.Invoice = invoice;
            }

            // One SaveChanges is one transaction: the invoice and all its lines
            // are saved together or not at all.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await _db.SaveChangesAsync(ct);
                    break;
                }
                catch (DbUpdateException ex) when (IsUniqueViolation(ex, "InvoiceNumber") && attempt < 3)
                {
                    // Someone else took this number a moment ago: take the next one.
                    invoice.InvoiceNumber = await NextNumberAsync(companyId, today, ct);
                }
                catch (DbUpdateException ex) when (IsUniqueViolation(ex, "PeriodStart"))
                {
                    _db.ChangeTracker.Clear();
                    return Skip($"Already invoiced for {monthName}.");
                }
            }

            var note = estimated ? " Water charge is estimated and will be corrected when the reading is entered." : "";

            return new InvoiceBuildResult(
                lease.Id, tenant, InvoiceBuildStatus.Created,
                $"{invoice.InvoiceNumber}: KSh {total:N2}, due {dueDate:dd MMM yyyy}.{note}",
                invoice.Id, invoice.InvoiceNumber);
        }

        // INV-2026-0001, numbered per company per year.
        private async Task<string> NextNumberAsync(int companyId, DateTime issued, CancellationToken ct)
        {
            var prefix = $"INV-{issued:yyyy}-";

            var last = await _db.Invoices
                .Where(i => i.CompanyId == companyId && i.InvoiceNumber.StartsWith(prefix))
                .OrderByDescending(i => i.InvoiceNumber.Length)
                .ThenByDescending(i => i.InvoiceNumber)
                .Select(i => i.InvoiceNumber)
                .FirstOrDefaultAsync(ct);

            var next = 1;
            if (last != null && int.TryParse(last.Substring(prefix.Length), out var n))
            {
                next = n + 1;
            }

            return $"{prefix}{next:0000}";
        }

        private static bool IsUniqueViolation(DbUpdateException ex, string constraintFragment) =>
            ex.InnerException is PostgresException pg
            && pg.SqlState == PostgresErrorCodes.UniqueViolation
            && (pg.ConstraintName?.Contains(constraintFragment, StringComparison.OrdinalIgnoreCase) ?? false);
    }
}

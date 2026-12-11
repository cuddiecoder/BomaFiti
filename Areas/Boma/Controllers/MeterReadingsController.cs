using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using Trustline.Boma.Services;
using BomaFiti.Areas.Boma.ViewModels;
using BomaFiti.Services;
using BomaFiti.Services.Boma;

namespace BomaFiti.Areas.Boma.Controllers
{
    [Area("Boma")]
    [Authorize(Policy = "ModuleAccess:boma")]
    [Authorize(Policy = "AreaAccess:boma:meter-readings")]
    public class MeterReadingsController : Controller
    {
        // A reading is flagged when consumption exceeds this multiple of the
        // unit's recent average, and is at least this many units.
        private const decimal SpikeMultiplier = 3m;
        private const decimal SpikeMinimumUnits = 5m;

        // A unit's first reading has no history to compare against, so a typo
        // (10 entered as 1000) would bill 990 units. Anything above this is held.
        private const decimal FirstReadingReviewUnits = 100m;

        private readonly BomaDbContext _boma;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly IBomaWaterBillNotifier _waterBills;

        public MeterReadingsController(BomaDbContext boma, ICurrentCompanyContext companyContext, IBomaWaterBillNotifier waterBills)
        {
            _boma = boma;
            _companyContext = companyContext;
            _waterBills = waterBills;
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SendWaterBill(int id, BomaNoticeChannel channel, bool resend = false, CancellationToken ct = default)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var result = await _waterBills.SendAsync(companyId.Value, id, channel,
                User.FindFirstValue(ClaimTypes.NameIdentifier), resend, ct);
            TempData[result.Success ? "StatusMessage" : "ErrorMessage"] = result.Message;
            return RedirectToAction(nameof(Readings));
        }

        private async Task<decimal?> CurrentRateAsync(int companyId, int propertyId)
        {
            var now = DateTime.UtcNow;
            return await _boma.WaterRateSettings
                .Where(w => w.CompanyId == companyId && (w.PropertyId == propertyId || w.PropertyId == null)
                         && w.EffectiveFrom <= now
                         && (w.EffectiveTo == null || w.EffectiveTo > now))
                .OrderByDescending(w => w.PropertyId == propertyId).ThenByDescending(w => w.EffectiveFrom)
                .Select(w => (decimal?)w.RatePerUnit)
                .FirstOrDefaultAsync();
        }

        private async Task<MeterReadingGridViewModel> BuildGridAsync(
            int companyId, int? propertyId, DateTime readingDate,
            Dictionary<int, MeterReadingRowInput>? posted)
        {
            var vm = new MeterReadingGridViewModel { ReadingDate = readingDate };
            var currentMonth = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            vm.AvailableMonths = Enumerable.Range(0, 36)
                .Select(offset => currentMonth.AddMonths(-offset)).ToList();
            if (!vm.AvailableMonths.Contains(new DateTime(readingDate.Year, readingDate.Month, 1, 0, 0, 0, DateTimeKind.Utc)))
                vm.AvailableMonths.Add(new DateTime(readingDate.Year, readingDate.Month, 1, 0, 0, 0, DateTimeKind.Utc));
            vm.AvailableMonths = vm.AvailableMonths.OrderByDescending(month => month).ToList();

            vm.Properties = await _boma.Properties
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .OrderBy(p => p.Name).ToListAsync();


            vm.FlaggedCount = await _boma.WaterMeterReadings
                .CountAsync(r => r.IsFlagged && r.Unit.Property.CompanyId == companyId);

            if (propertyId == null) return vm;

            vm.Property = vm.Properties.FirstOrDefault(p => p.Id == propertyId);
            if (vm.Property == null) return vm;
            vm.RatePerUnit = await CurrentRateAsync(companyId, propertyId.Value);

            // Water is billed to a lease, so only units with an active lease get a row.
            var leases = await _boma.Leases
                .Include(l => l.Tenant)
                .Include(l => l.Unit).ThenInclude(u => u.UnitType)
                .Where(l => l.IsActive && l.Unit.PropertyId == propertyId)
                .OrderBy(l => l.Unit.UnitNumber)
                .ToListAsync();

            var unitIds = leases.Select(l => l.UnitId).Distinct().ToList();

            // Latest reading per unit, in two simple queries.
            var monthStart = new DateTime(readingDate.Year, readingDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var latestIds = await _boma.WaterMeterReadings
                .Where(r => unitIds.Contains(r.UnitId) && (r.MonthStart < monthStart || (r.MonthStart == null && r.ReadingDate < monthStart)))
                .GroupBy(r => r.UnitId)
                .Select(g => g.Max(r => r.Id))
                .ToListAsync();

            var latestByUnit = (await _boma.WaterMeterReadings
                .Where(r => latestIds.Contains(r.Id))
                .ToListAsync())
                .ToDictionary(r => r.UnitId);
            var currentMonthReadings = await _boma.WaterMeterReadings.Where(r => unitIds.Contains(r.UnitId)
                && (r.MonthStart == monthStart || (r.MonthStart == null && r.ReadingDate >= monthStart && r.ReadingDate < monthStart.AddMonths(1))))
                .OrderByDescending(r => r.Id).ToListAsync();
            var currentMonthByUnit = currentMonthReadings.GroupBy(r => r.UnitId).ToDictionary(g => g.Key, g => g.First());

            foreach (var lease in leases)
            {
                latestByUnit.TryGetValue(lease.UnitId, out var last);
                currentMonthByUnit.TryGetValue(lease.UnitId, out var currentMonthReading);
                MeterReadingRowInput? input = null;
                posted?.TryGetValue(lease.UnitId, out input);

                vm.Rows.Add(new MeterReadingGridRow
                {
                    UnitId = lease.UnitId,
                    UnitNumber = lease.Unit.UnitNumber,
                    UnitTypeName = lease.Unit.UnitType.Name,
                    TenantName = lease.Tenant.Name,
                    TenantPhone = lease.Tenant.Phone,
                    PreviousReading = last?.CurrentReading,
                    LastReadingDate = last?.ReadingDate,
                    EnteredPrevious = input?.PreviousReading,
                    CurrentReading = input?.CurrentReading,
                    MeterReset = input?.MeterReset ?? false,
                    IsReadThisMonth = currentMonthReading != null,
                    SavedCurrentReading = currentMonthReading?.CurrentReading
                });
            }

            return vm;
        }

        // ==================== ENTRY GRID ====================

        public async Task<IActionResult> Index(int? propertyId, DateTime? month)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var selectedMonth = month == null ? DateTime.UtcNow.Date : new DateTime(month.Value.Year, month.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var vm = await BuildGridAsync(companyId.Value, propertyId, selectedMonth, null);
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Save(int propertyId, DateTime readingDate, List<MeterReadingRowInput> rows)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var property = await _boma.Properties
                .FirstOrDefaultAsync(p => p.Id == propertyId && p.CompanyId == companyId);
            if (property == null) return NotFound();

            rows ??= new List<MeterReadingRowInput>();
            var errors = new List<string>();

            if (readingDate.Year < 2000) errors.Add("Enter a valid reading date.");
            readingDate = DateTime.SpecifyKind(readingDate.Date, DateTimeKind.Utc);
            var monthStart = new DateTime(readingDate.Year, readingDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            if (readingDate > DateTime.UtcNow.Date.AddDays(1))
                errors.Add("The reading date cannot be in the future.");

            var entries = rows.Where(r => r.CurrentReading != null).ToList();
            if (entries.Count == 0 && errors.Count == 0)
                errors.Add("Enter at least one reading.");
            if (entries.GroupBy(e => e.UnitId).Any(g => g.Count() > 1))
                errors.Add("A unit was submitted more than once.");

            var leasedUnits = (await _boma.Leases
                .Include(l => l.Unit)
                .Where(l => l.IsActive && l.Unit.PropertyId == propertyId)
                .ToListAsync())
                .GroupBy(l => l.UnitId)
                .ToDictionary(g => g.Key, g => g.First().Unit);

            var toAdd = new List<WaterMeterReading>();
            var flaggedMessages = new List<string>();
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

            if (errors.Count == 0)
            {
                foreach (var entry in entries)
                {
                    if (!leasedUnits.TryGetValue(entry.UnitId, out var unit))
                    {
                        errors.Add("A reading was submitted for a unit that has no active lease in this property.");
                        continue;
                    }

                    var label = $"Unit {unit.UnitNumber}";
                    if (await _boma.WaterMeterReadings.AnyAsync(r => r.UnitId == unit.Id &&
                        (r.MonthStart == monthStart || (r.MonthStart == null && r.ReadingDate >= monthStart && r.ReadingDate < monthStart.AddMonths(1)))))
                    {
                        errors.Add($"{label}: a reading is already saved for {monthStart:MMMM yyyy}. Edit the existing reading instead.");
                        continue;
                    }
                    var current = entry.CurrentReading!.Value;

                    if (current < 0)
                    {
                        errors.Add($"{label}: the reading cannot be negative.");
                        continue;
                    }

                    var last = await _boma.WaterMeterReadings
                        .Where(r => r.UnitId == unit.Id)
                        .OrderByDescending(r => r.Id)
                        .FirstOrDefaultAsync();

                    decimal previous, consumed;
                    var reset = false;
                    string? notes = null;

                    if (last == null)
                    {
                        if (entry.PreviousReading != null)
                        {
                            // First reading for this unit, with the meter's previous
                            // reading supplied: the difference is billed.
                            var typedPrevious = entry.PreviousReading.Value;

                            if (typedPrevious < 0)
                            {
                                errors.Add($"{label}: the previous reading cannot be negative.");
                                continue;
                            }

                            if (current < typedPrevious)
                            {
                                errors.Add($"{label}: {current:N2} is lower than the previous reading you entered ({typedPrevious:N2}).");
                                continue;
                            }

                            previous = typedPrevious;
                            consumed = current - typedPrevious;
                            notes = "First reading, previous reading entered";
                        }
                        else
                        {
                            // Opening reading: sets the baseline, charges nothing.
                            previous = current;
                            consumed = 0;
                            notes = "Opening reading";
                        }
                    }
                    else
                    {
                        if (readingDate < last.ReadingDate.Date)
                        {
                            errors.Add($"{label}: the date is earlier than the last reading ({last.ReadingDate:dd MMM yyyy}).");
                            continue;
                        }

                        previous = last.CurrentReading;

                        if (entry.MeterReset)
                        {
                            reset = true;
                            consumed = current;
                            notes = "Meter replaced";
                        }
                        else if (current < previous)
                        {
                            errors.Add($"{label}: {current:N2} is lower than the previous reading ({previous:N2}). If the meter was replaced, tick \"Meter replaced\".");
                            continue;
                        }
                        else
                        {
                            consumed = current - previous;
                        }
                    }

                    var flagged = false;

                    if (last == null && consumed > FirstReadingReviewUnits)
                    {
                        flagged = true;
                        flaggedMessages.Add($"{label} first reading uses {consumed:N2} units");
                    }

                    if (last != null && consumed >= SpikeMinimumUnits)
                    {
                        var history = await _boma.WaterMeterReadings
                            .Where(r => r.UnitId == unit.Id && r.UnitsConsumed > 0)
                            .OrderByDescending(r => r.Id)
                            .Take(6)
                            .Select(r => r.UnitsConsumed)
                            .ToListAsync();

                        if (history.Count >= 2)
                        {
                            var average = history.Average();
                            if (average > 0 && consumed > average * SpikeMultiplier)
                            {
                                flagged = true;
                                flaggedMessages.Add($"{label} used {consumed:N2} units against a typical {average:N2}");
                            }
                        }
                    }

                    toAdd.Add(new WaterMeterReading
                    {
                        UnitId = unit.Id,
                        ReadingDate = readingDate,
                        MonthStart = monthStart,
                        PreviousReading = previous,
                        CurrentReading = current,
                        UnitsConsumed = consumed,
                        MeterReset = reset,
                        IsFlagged = flagged,
                        Notes = notes,
                        CreatedByUserId = userId,
                        CreatedAtUtc = DateTime.UtcNow
                    });
                }
            }

            if (errors.Count > 0)
            {
                // Re-render the grid with everything the user typed kept.
                var postedLookup = rows
                    .GroupBy(r => r.UnitId)
                    .ToDictionary(g => g.Key, g => g.First());

                var vm = await BuildGridAsync(companyId.Value, propertyId, readingDate, postedLookup);
                vm.Errors = errors;
                return View("Index", vm);
            }

            foreach (var rd in toAdd)
            {
                var nextInvoice = await _boma.Invoices.Include(i => i.Lines)
                    .FirstOrDefaultAsync(i => i.CompanyId == companyId && i.Lease.UnitId == rd.UnitId
                        && i.PeriodStart == monthStart.AddMonths(1) && i.Status != InvoiceStatus.Void);
                if (nextInvoice?.WaterEstimated == true)
                {
                    rd.Invoice = nextInvoice;
                    nextInvoice.WaterPreviousReading = rd.PreviousReading;
                    nextInvoice.WaterCurrentReading = rd.CurrentReading;
                    nextInvoice.WaterUnits = rd.UnitsConsumed;
                    nextInvoice.WaterUsageMonth = monthStart;
                    nextInvoice.WaterAmount = WaterBillingRules.Charge(rd.UnitsConsumed, nextInvoice.WaterRate);
                    nextInvoice.WaterEstimated = false;
                    var waterLine = nextInvoice.Lines.FirstOrDefault(l => l.LineType == InvoiceLineType.Water);
                    if (waterLine != null)
                    {
                        waterLine.Description = $"Water {rd.PreviousReading:N2} to {rd.CurrentReading:N2} for {monthStart:MMMM yyyy}";
                        waterLine.Quantity = rd.UnitsConsumed;
                        waterLine.Amount = nextInvoice.WaterAmount;
                    }
                    nextInvoice.TotalAmount = nextInvoice.RentAmount + nextInvoice.WaterAmount + nextInvoice.ChargesAmount;
                    await RebalanceInvoicePaymentsAsync(nextInvoice);
                }
            }
            _boma.WaterMeterReadings.AddRange(toAdd);
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Saved {toAdd.Count} reading(s) for {property.Name}.";

            if (flaggedMessages.Count > 0)
            {
                var shown = string.Join("; ", flaggedMessages.Take(5));
                var more = flaggedMessages.Count > 5 ? $" (and {flaggedMessages.Count - 5} more)" : "";
                TempData["FlaggedMessage"] =
                    $"Please verify: {shown}{more}. These are held for review before billing.";
            }

            return RedirectToAction(nameof(Index), new { propertyId });
        }

        // ==================== HISTORY / REVIEW ====================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, decimal currentReading, bool meterReset, string? reason)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var reading = await _boma.WaterMeterReadings.Include(r => r.Unit).ThenInclude(u => u.Property)
                .Include(r => r.Invoice).ThenInclude(i => i!.Lines)
                .Include(r => r.WaterBill)
                .FirstOrDefaultAsync(r => r.Id == id && r.Unit.Property.CompanyId == companyId);
            if (reading == null) return NotFound();
            if (!WaterBillingRules.IsValidReading(currentReading, reading.PreviousReading, meterReset))
            {
                TempData["ErrorMessage"] = "The reading must be non-negative and cannot be below the previous reading unless the meter was reset or replaced.";
                return RedirectToAction(nameof(Readings), new { unitId = reading.UnitId });
            }
            var nextReading = await _boma.WaterMeterReadings.Where(r => r.UnitId == reading.UnitId && r.Id != reading.Id
                    && (r.MonthStart > reading.MonthStart || (r.MonthStart == null && r.ReadingDate > reading.ReadingDate)))
                .OrderBy(r => r.MonthStart ?? r.ReadingDate).FirstOrDefaultAsync();
            if (nextReading != null && !nextReading.MeterReset && currentReading > nextReading.CurrentReading)
            {
                TempData["ErrorMessage"] = "This change would make the next reading invalid. Correct the next month first.";
                return RedirectToAction(nameof(Readings), new { unitId = reading.UnitId });
            }

            var oldCurrent = reading.CurrentReading;
            var oldUnits = reading.UnitsConsumed;
            var oldPrevious = reading.PreviousReading;
            var oldReset = reading.MeterReset;
            reading.CurrentReading = currentReading;
            reading.MeterReset = meterReset;
            reading.UnitsConsumed = meterReset ? currentReading : currentReading - reading.PreviousReading;
            reading.Notes = string.IsNullOrWhiteSpace(reason) ? reading.Notes : reason.Trim();
            _boma.WaterMeterReadingAudits.Add(new WaterMeterReadingAudit
            {
                ReadingId = reading.Id, PreviousCurrentReading = oldCurrent,
                NewCurrentReading = reading.CurrentReading, PreviousUnitsConsumed = oldUnits,
                NewUnitsConsumed = reading.UnitsConsumed,
                PreviousPreviousReading = oldPrevious, NewPreviousReading = reading.PreviousReading,
                PreviousMeterReset = oldReset, NewMeterReset = reading.MeterReset,
                ChangedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown",
                ChangedAtUtc = DateTime.UtcNow, Reason = reason
            });

            if (nextReading != null && !nextReading.MeterReset)
            {
                var oldNextUnits = nextReading.UnitsConsumed;
                var oldNextPrevious = nextReading.PreviousReading;
                nextReading.PreviousReading = currentReading;
                nextReading.UnitsConsumed = nextReading.CurrentReading - currentReading;
                _boma.WaterMeterReadingAudits.Add(new WaterMeterReadingAudit
                {
                    ReadingId = nextReading.Id, PreviousCurrentReading = nextReading.CurrentReading,
                    NewCurrentReading = nextReading.CurrentReading, PreviousUnitsConsumed = oldNextUnits,
                    NewUnitsConsumed = nextReading.UnitsConsumed,
                    PreviousPreviousReading = oldNextPrevious, NewPreviousReading = nextReading.PreviousReading,
                    PreviousMeterReset = nextReading.MeterReset, NewMeterReset = nextReading.MeterReset,
                    ChangedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown",
                    ChangedAtUtc = DateTime.UtcNow, Reason = $"Previous month reading corrected: {reason}"
                });
                await UpdateLinkedInvoiceWaterAsync(nextReading, companyId.Value);
            }

            await UpdateLinkedInvoiceWaterAsync(reading, companyId.Value);
            await _boma.SaveChangesAsync();
            TempData["StatusMessage"] = "Reading updated. Its invoice balance was recalculated from posted payments.";
            return RedirectToAction(nameof(Readings), new { unitId = reading.UnitId });
        }

        private async Task UpdateLinkedInvoiceWaterAsync(WaterMeterReading reading, int companyId)
        {
            var separateBill = await _boma.WaterBills.FirstOrDefaultAsync(b => b.ReadingId == reading.Id && b.CompanyId == companyId);
            if (separateBill != null)
            {
                separateBill.Units = reading.UnitsConsumed;
                separateBill.Amount = WaterBillingRules.Charge(reading.UnitsConsumed, separateBill.Rate);
                return;
            }
            if (reading.Invoice == null)
            {
                reading.Invoice = await _boma.Invoices.Include(i => i.Lines)
                    .FirstOrDefaultAsync(i => i.CompanyId == companyId && i.Lease.UnitId == reading.UnitId
                        && i.PeriodStart == (reading.MonthStart ?? new DateTime(reading.ReadingDate.Year, reading.ReadingDate.Month, 1, 0, 0, 0, DateTimeKind.Utc)).AddMonths(1)
                        && i.Status != InvoiceStatus.Void);
            }
            var invoice = reading.Invoice;
            if (invoice == null) return;
            var waterLine = invoice.Lines.FirstOrDefault(l => l.LineType == InvoiceLineType.Water);
            var rate = waterLine?.UnitPrice ?? invoice.WaterRate;
            invoice.WaterUnits = reading.UnitsConsumed;
            invoice.WaterUsageMonth = reading.MonthStart ?? new DateTime(reading.ReadingDate.Year, reading.ReadingDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            invoice.WaterPreviousReading = reading.PreviousReading;
            invoice.WaterCurrentReading = reading.CurrentReading;
            invoice.WaterRate = rate;
            invoice.WaterAmount = WaterBillingRules.Charge(reading.UnitsConsumed, rate);
            invoice.WaterEstimated = false;
            if (waterLine != null)
            {
                waterLine.Quantity = reading.UnitsConsumed;
                waterLine.Amount = invoice.WaterAmount;
                waterLine.Description = $"Water {reading.PreviousReading:N2} to {reading.CurrentReading:N2} for {(reading.MonthStart ?? reading.ReadingDate):MMMM yyyy}";
            }
            invoice.TotalAmount = invoice.RentAmount + invoice.WaterAmount + invoice.ChargesAmount;
            await RebalanceInvoicePaymentsAsync(invoice);
            invoice.Status = invoice.AmountPaid >= invoice.TotalAmount ? InvoiceStatus.Paid
                : invoice.AmountPaid > 0 ? InvoiceStatus.PartiallyPaid : InvoiceStatus.Issued;
        }

        private async Task RebalanceInvoicePaymentsAsync(Invoice invoice)
        {
            var allocations = await _boma.PaymentAllocations.Include(a => a.Payment)
                .Where(a => a.InvoiceId == invoice.Id && a.Payment.Status == PaymentStatus.Posted)
                .OrderByDescending(a => a.Payment.ReceivedDate).ThenByDescending(a => a.Id).ToListAsync();
            var excess = Math.Max(0m, allocations.Sum(a => a.Amount) - invoice.TotalAmount);
            foreach (var allocation in allocations)
            {
                if (excess <= 0) break;
                var release = Math.Min(excess, allocation.Amount);
                allocation.Amount -= release;
                excess -= release;
            }
            invoice.AmountPaid = allocations.Sum(a => a.Amount);
        }

        public async Task<IActionResult> Readings(int? unitId, bool flaggedOnly = false, DateTime? month = null,
            int? propertyId = null, int? unitTypeId = null, string? paymentStatus = null, string? search = null)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var query = _boma.WaterMeterReadings
                .Include(r => r.Unit).ThenInclude(u => u.Property)
                .Include(r => r.Invoice)
                .Include(r => r.WaterBill).ThenInclude(b => b!.Allocations).ThenInclude(a => a.Payment)
                .Where(r => r.Unit.Property.CompanyId == companyId);

            if (unitId != null) query = query.Where(r => r.UnitId == unitId);
            if (propertyId != null) query = query.Where(r => r.Unit.PropertyId == propertyId);
            if (unitTypeId != null) query = query.Where(r => r.Unit.UnitTypeId == unitTypeId);
            if (month != null)
            {
                var start = new DateTime(month.Value.Year, month.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                var end = start.AddMonths(1);
                query = query.Where(r => r.MonthStart == start || (r.MonthStart == null && r.ReadingDate >= start && r.ReadingDate < end));
            }
            if (paymentStatus == "paid") query = query.Where(r => r.Invoice != null && r.Invoice.Status == InvoiceStatus.Paid);
            if (paymentStatus == "partial") query = query.Where(r => r.Invoice != null && r.Invoice.Status == InvoiceStatus.PartiallyPaid);
            if (paymentStatus == "unpaid") query = query.Where(r => r.Invoice != null && r.Invoice.Status == InvoiceStatus.Issued);
            if (flaggedOnly) query = query.Where(r => r.IsFlagged);

            var searchText = (search ?? string.Empty).Trim();
            if (searchText.Length > 100) searchText = searchText[..100];
            var searchLower = searchText.ToLowerInvariant();
            var searchDigits = new string(searchText.Where(char.IsDigit).ToArray());
            var phoneTerms = PhoneSearchTerms(searchDigits);
            if (searchText.Length > 0)
                query = query.Where(reading => reading.Unit.UnitNumber.ToLower().Contains(searchLower) ||
                    _boma.Leases.Any(lease => lease.UnitId == reading.UnitId && lease.Tenant.CompanyId == companyId &&
                        (lease.Tenant.Name.ToLower().Contains(searchLower) ||
                         (phoneTerms.Length > 0 && lease.Tenant.Phone != null && phoneTerms.Any(term => lease.Tenant.Phone.Contains(term))))));

            var readings = await query
                .OrderByDescending(r => r.ReadingDate).ThenByDescending(r => r.Id)
                .ToListAsync();

            // Only the newest reading of a unit can be deleted - deleting from
            // the middle would break the chain of previous -> current.
            var unitIds = readings.Select(r => r.UnitId).Distinct().ToList();
            var latestIds = await _boma.WaterMeterReadings
                .Where(r => unitIds.Contains(r.UnitId))
                .GroupBy(r => r.UnitId)
                .Select(g => g.Max(r => r.Id))
                .ToListAsync();

            ViewBag.LatestIds = new HashSet<int>(latestIds);
            ViewBag.FlaggedOnly = flaggedOnly;
            ViewBag.Properties = await _boma.Properties.Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.Name).ToListAsync();
            ViewBag.UnitTypes = await _boma.UnitTypes.Where(t => t.CompanyId == companyId && (propertyId == null || _boma.Units.Any(u => u.UnitTypeId == t.Id && u.PropertyId == propertyId))).OrderBy(t => t.Name).ToListAsync();
            var availableMonthParts = await _boma.WaterMeterReadings.AsNoTracking()
                .Where(reading => reading.Unit.Property.CompanyId == companyId)
                .Select(reading => new { Month = (reading.MonthStart ?? reading.ReadingDate).Month, Year = (reading.MonthStart ?? reading.ReadingDate).Year })
                .Distinct()
                .OrderByDescending(item => item.Year).ThenByDescending(item => item.Month)
                .ToListAsync();
            var availableMonths = availableMonthParts
                .Select(item => new DateTime(item.Year, item.Month, 1, 0, 0, 0, DateTimeKind.Utc)).ToList();
            if (month != null && !availableMonths.Contains(new DateTime(month.Value.Year, month.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc)))
                availableMonths.Insert(0, new DateTime(month.Value.Year, month.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc));

            var monthReadings = _boma.WaterMeterReadings.AsNoTracking()
                .Where(r => r.Unit.Property.CompanyId == companyId);
            if (month != null)
            {
                var monthStart = new DateTime(month.Value.Year, month.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                var monthEnd = monthStart.AddMonths(1);
                monthReadings = monthReadings.Where(r => r.MonthStart == monthStart ||
                    (r.MonthStart == null && r.ReadingDate >= monthStart && r.ReadingDate < monthEnd));
            }
            var monthlyRows = await monthReadings.Select(r => new
            {
                r.UnitsConsumed,
                PropertyId = r.Unit.PropertyId,
                UsageMonth = r.MonthStart ?? r.ReadingDate,
                Charge = r.WaterBill != null ? (decimal?)r.WaterBill.Amount
                    : r.Invoice != null ? (decimal?)r.Invoice.WaterAmount : null
            }).ToListAsync();
            var monthRates = await _boma.WaterRateSettings.AsNoTracking()
                .Where(rate => rate.CompanyId == companyId && (rate.PropertyId == null || monthlyRows.Select(r => r.PropertyId).Contains(rate.PropertyId.Value)))
                .ToListAsync();
            var billingMonth = month == null
                ? new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc)
                : new DateTime(month.Value.Year, month.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var billingMonthEnd = billingMonth.AddMonths(1).AddTicks(-1);
            var usageTotal = monthlyRows.Sum(r => r.UnitsConsumed);
            var chargeTotal = monthlyRows.Sum(r =>
            {
                var usageMonth = new DateTime(r.UsageMonth.Year, r.UsageMonth.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                var usageMonthEnd = usageMonth.AddMonths(1).AddTicks(-1);
                var rate = monthRates.Where(item => (item.PropertyId == r.PropertyId || item.PropertyId == null)
                        && item.EffectiveFrom <= usageMonthEnd && (item.EffectiveTo == null || item.EffectiveTo > usageMonthEnd))
                    .OrderByDescending(item => item.PropertyId == r.PropertyId).ThenByDescending(item => item.EffectiveFrom)
                    .Select(item => (decimal?)item.RatePerUnit).FirstOrDefault() ?? 0m;
                return r.Charge ?? WaterBillingRules.Charge(r.UnitsConsumed, rate);
            });
            ViewBag.MonthUsageTotal = usageTotal;
            ViewBag.MonthChargeTotal = chargeTotal;
            var priorWaterBalances = await _boma.WaterBills.AsNoTracking()
                .Where(b => b.CompanyId == companyId && b.UsageMonth < billingMonth)
                .Select(b => (decimal?)(b.Amount - b.Allocations.Where(a => a.Payment.Status == PaymentStatus.Posted).Sum(a => (decimal?)a.Amount)))
                .ToListAsync();
            ViewBag.WaterArrearsTotal = priorWaterBalances.Sum(balance => Math.Max(0, balance ?? 0));

            var labels = new Dictionary<int, (string Name, string? Phone)>();
            var readingInvoiceIds = readings.Where(r => r.InvoiceId != null).Select(r => r.InvoiceId!.Value).Distinct().ToArray();
            var paymentAllocations = readingInvoiceIds.Length == 0 ? new List<PaymentAllocation>() : await _boma.PaymentAllocations
                .Include(a => a.Payment).Where(a => a.InvoiceId != null && readingInvoiceIds.Contains(a.InvoiceId.Value)).ToListAsync();
            var waterAmountsByReading = new Dictionary<int, (decimal Charge, decimal Paid, decimal Due)>();
            foreach (var reading in readings)
            {
                var readingMonth = reading.MonthStart ?? new DateTime(reading.ReadingDate.Year, reading.ReadingDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                var invoice = reading.Invoice != null && (reading.Invoice.WaterUsageMonth ?? reading.Invoice.PeriodStart.AddMonths(-1)) == readingMonth
                    ? reading.Invoice : null;
                var charge = reading.WaterBill?.Amount ?? invoice?.WaterAmount ?? WaterBillingRules.Charge(reading.UnitsConsumed,
                    monthRates.Where(rate => (rate.PropertyId == reading.Unit.PropertyId || rate.PropertyId == null)
                            && rate.EffectiveFrom <= readingMonth.AddMonths(1).AddTicks(-1)
                            && (rate.EffectiveTo == null || rate.EffectiveTo > readingMonth.AddMonths(1).AddTicks(-1)))
                        .OrderByDescending(rate => rate.PropertyId == reading.Unit.PropertyId).ThenByDescending(rate => rate.EffectiveFrom)
                        .Select(rate => (decimal?)rate.RatePerUnit).FirstOrDefault() ?? 0m);
                var paid = reading.WaterBill?.Paid ?? 0m;
                if (invoice != null)
                {
                    var allocations = paymentAllocations.Where(a => a.InvoiceId == invoice.Id && a.Payment.Status == PaymentStatus.Posted).ToList();
                    var explicitWater = allocations.Where(a => a.Type == PaymentAllocationType.Water).Sum(a => a.Amount);
                    var combined = allocations.Where(a => a.Type == PaymentAllocationType.Combined).Sum(a => a.Amount);
                    paid = Math.Min(charge, explicitWater + Math.Max(0, combined - Math.Max(0, invoice.TotalAmount - invoice.WaterAmount)));
                }
                waterAmountsByReading[reading.Id] = (charge, paid, Math.Max(0, charge - paid));
            }
            if (readings.Count > 0)
            {
                var readingUnitIds = readings.Select(reading => reading.UnitId).Distinct().ToArray();
                var leases = await _boma.Leases.AsNoTracking()
                    .Where(lease => readingUnitIds.Contains(lease.UnitId) && lease.Tenant.CompanyId == companyId)
                    .Select(lease => new { lease.UnitId, lease.StartDate, lease.EndDate, lease.IsActive, lease.Tenant.Name, lease.Tenant.Phone })
                    .ToListAsync();
                foreach (var reading in readings)
                {
                    var monthStart = reading.MonthStart ?? new DateTime(reading.ReadingDate.Year, reading.ReadingDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                    var readingMonthEnd = monthStart.AddMonths(1).AddTicks(-1);
                    var tenant = leases.Where(lease => lease.UnitId == reading.UnitId && lease.StartDate <= readingMonthEnd &&
                            (lease.EndDate == null || lease.EndDate >= monthStart))
                        .OrderByDescending(lease => lease.IsActive).ThenByDescending(lease => lease.StartDate)
                        .FirstOrDefault();
                    if (tenant != null) labels[reading.Id] = (tenant.Name, tenant.Phone);
                }
            }

            ViewBag.Month = month; ViewBag.AvailableMonths = availableMonths; ViewBag.Search = searchText;
            ViewBag.PropertyId = propertyId; ViewBag.UnitTypeId = unitTypeId; ViewBag.PaymentStatus = paymentStatus;
            ViewBag.TenantLabels = labels;
            ViewBag.WaterAmounts = waterAmountsByReading;

            return View(readings);
        }

        [HttpGet]
        public async Task<IActionResult> ExportCsv(int? unitId, bool flaggedOnly = false, DateTime? month = null,
            int? propertyId = null, int? unitTypeId = null, string? paymentStatus = null, string? search = null)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();
            var query = _boma.WaterMeterReadings.AsNoTracking()
                .Include(r => r.Unit).ThenInclude(u => u.Property)
                .Include(r => r.Unit).ThenInclude(u => u.UnitType)
                .Include(r => r.Invoice)
                .Where(r => r.Unit.Property.CompanyId == companyId);
            if (unitId != null) query = query.Where(r => r.UnitId == unitId);
            if (propertyId != null) query = query.Where(r => r.Unit.PropertyId == propertyId);
            if (unitTypeId != null) query = query.Where(r => r.Unit.UnitTypeId == unitTypeId);
            if (month != null)
            {
                var start = new DateTime(month.Value.Year, month.Value.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                var end = start.AddMonths(1);
                query = query.Where(r => r.MonthStart == start || (r.MonthStart == null && r.ReadingDate >= start && r.ReadingDate < end));
            }
            if (paymentStatus == "paid") query = query.Where(r => r.Invoice != null && r.Invoice.Status == InvoiceStatus.Paid);
            if (paymentStatus == "partial") query = query.Where(r => r.Invoice != null && r.Invoice.Status == InvoiceStatus.PartiallyPaid);
            if (paymentStatus == "unpaid") query = query.Where(r => r.Invoice != null && r.Invoice.Status == InvoiceStatus.Issued);
            if (flaggedOnly) query = query.Where(r => r.IsFlagged);
            var searchText = (search ?? string.Empty).Trim();
            if (searchText.Length > 100) searchText = searchText[..100];
            var searchLower = searchText.ToLowerInvariant();
            var searchDigits = new string(searchText.Where(char.IsDigit).ToArray());
            var phoneTerms = PhoneSearchTerms(searchDigits);
            if (searchText.Length > 0)
                query = query.Where(reading => reading.Unit.UnitNumber.ToLower().Contains(searchLower) ||
                    _boma.Leases.Any(lease => lease.UnitId == reading.UnitId && lease.Tenant.CompanyId == companyId &&
                        (lease.Tenant.Name.ToLower().Contains(searchLower) ||
                         (phoneTerms.Length > 0 && lease.Tenant.Phone != null && phoneTerms.Any(term => lease.Tenant.Phone.Contains(term))))));
            var readings = await query.OrderByDescending(r => r.MonthStart ?? r.ReadingDate).ThenBy(r => r.Unit.UnitNumber).ToListAsync();
            var bytes = BomaExcelCsv.Create(
                new[] { "Property", "Unit", "House type", "Reading month", "Read date", "Previous", "Current", "Units used", "Meter reset/replaced", "Flagged", "Invoice", "Invoice status", "Water rate", "Water amount", "Notes" },
                readings.Select(r => new object?[] { r.Unit.Property.Name, r.Unit.UnitNumber, r.Unit.UnitType.Name,
                    r.MonthStart ?? new DateTime(r.ReadingDate.Year, r.ReadingDate.Month, 1), r.ReadingDate,
                    r.PreviousReading, r.CurrentReading, r.UnitsConsumed, r.MeterReset, r.IsFlagged,
                    r.Invoice?.InvoiceNumber, r.Invoice?.Status.ToString(), r.Invoice?.WaterRate,
                    r.Invoice?.WaterAmount, r.Notes }));
            return File(bytes, "text/csv; charset=utf-8", $"meter-readings-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Confirm(int id, bool flaggedOnly)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var reading = await _boma.WaterMeterReadings
                .Include(r => r.Unit).ThenInclude(u => u.Property)
                .FirstOrDefaultAsync(r => r.Id == id && r.Unit.Property.CompanyId == companyId);

            if (reading == null) return NotFound();

            reading.IsFlagged = false;
            await _boma.SaveChangesAsync();

            TempData["StatusMessage"] = $"Reading for unit {reading.Unit.UnitNumber} confirmed.";
            return RedirectToAction(nameof(Readings), new { flaggedOnly });
        }

        private static string[] PhoneSearchTerms(string digits)
        {
            if (string.IsNullOrWhiteSpace(digits)) return Array.Empty<string>();
            var terms = new HashSet<string> { digits };
            if (digits.Length >= 9) terms.Add(digits[^9..]);
            if (digits.StartsWith("254") && digits.Length == 12) terms.Add("0" + digits[3..]);
            else if (digits.StartsWith('0') && digits.Length == 10) terms.Add("254" + digits[1..]);
            return terms.Where(term => term.Length >= 4).ToArray();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id, bool flaggedOnly)
        {
            var companyId = await _companyContext.GetEffectiveCompanyIdAsync();
            if (companyId == null) return Forbid();

            var reading = await _boma.WaterMeterReadings
                .Include(r => r.Unit).ThenInclude(u => u.Property)
                .FirstOrDefaultAsync(r => r.Id == id && r.Unit.Property.CompanyId == companyId);

            if (reading == null) return NotFound();

            // A billed reading is part of an issued invoice. Deleting it would
            // quietly change history, so it is refused.
            if (reading.InvoiceId != null)
            {
                TempData["StatusMessage"] = "This reading has already been billed on an invoice, so it cannot be deleted.";
                return RedirectToAction(nameof(Readings), new { flaggedOnly });
            }

            var newestId = await _boma.WaterMeterReadings
                .Where(r => r.UnitId == reading.UnitId)
                .MaxAsync(r => r.Id);

            if (reading.Id != newestId)
            {
                TempData["StatusMessage"] = "Only the newest reading of a unit can be deleted.";
            }
            else
            {
                _boma.WaterMeterReadings.Remove(reading);
                await _boma.SaveChangesAsync();
                TempData["StatusMessage"] = $"Deleted the latest reading for unit {reading.Unit.UnitNumber}. You can enter it again from the grid.";
            }

            return RedirectToAction(nameof(Readings), new { flaggedOnly });
        }
    }
}

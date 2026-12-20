using System;
using System.Collections.Generic;
using System.Linq;
using Trustline.Boma.Models;

namespace Trustline.Boma.Services;

/// <summary>Resolves overlapping recurring-charge scopes with the tenant's closest assignment winning.</summary>
public static class RecurringChargeRules
{
    public static IReadOnlyList<ChargeTypeAssignment> Resolve(
        IEnumerable<ChargeTypeAssignment> assignments, int propertyId, int unitId, int leaseId,
        int? blockId, DateTime invoicePeriod)
    {
        var period = new DateTime(invoicePeriod.Year, invoicePeriod.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return assignments.Where(a => a.IsActive
                && (!a.EffectiveFrom.HasValue || a.EffectiveFrom.Value <= period)
                && (!a.EffectiveTo.HasValue || a.EffectiveTo.Value >= period)
                && (a.AppliesCompanyWide || a.PropertyId == propertyId || a.BlockId == blockId && blockId.HasValue
                    || a.UnitId == unitId || a.LeaseId == leaseId))
            .GroupBy(a => a.ChargeTypeId)
            .Select(group => group.OrderByDescending(a => Specificity(a, blockId)).ThenByDescending(a => a.Id).First())
            .OrderBy(a => a.ChargeTypeId)
            .ToList();
    }

    public static int Specificity(ChargeTypeAssignment assignment, int? blockId) =>
        assignment.LeaseId.HasValue ? 5 : assignment.UnitId.HasValue ? 4
        : assignment.BlockId.HasValue && assignment.BlockId == blockId ? 3
        : assignment.PropertyId.HasValue ? 2 : assignment.AppliesCompanyWide ? 1 : 0;
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace Trustline.Boma.Services
{
    /// <summary>Small, deterministic billing rules shared by invoice generation and tests.</summary>
    public static class WaterBillingRules
    {
        public static DateTime UsageMonth(DateTime invoiceMonth) =>
            new DateTime(invoiceMonth.Year, invoiceMonth.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-1);

        public static decimal AverageUse(IEnumerable<decimal> recentMonths)
        {
            var values = recentMonths.Take(3).ToArray();
            if (values.Length == 0) throw new InvalidOperationException("Water history is required for an estimate.");
            return Math.Round(values.Average(), 2, MidpointRounding.AwayFromZero);
        }

        public static decimal Charge(decimal units, decimal rate) => Math.Round(units * rate, 2, MidpointRounding.AwayFromZero);

        public static bool IsValidReading(decimal current, decimal previous, bool meterReset) =>
            current >= 0 && (meterReset || current >= previous);
    }
}

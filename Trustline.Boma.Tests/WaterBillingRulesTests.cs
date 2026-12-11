using Trustline.Boma.Services;
using Xunit;

namespace Trustline.Boma.Tests;

public class WaterBillingRulesTests
{
    [Fact]
    public void January_usage_is_billed_on_February_invoice()
    {
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            WaterBillingRules.UsageMonth(new DateTime(2026, 2, 1)));
    }

    [Fact]
    public void November_usage_is_billed_on_December_invoice()
    {
        Assert.Equal(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
            WaterBillingRules.UsageMonth(new DateTime(2026, 12, 1)));
    }

    [Fact]
    public void Estimate_averages_at_most_three_months_including_zero_use()
    {
        Assert.Equal(4m, WaterBillingRules.AverageUse(new[] { 0m, 6m, 6m, 100m }));
    }

    [Fact]
    public void Estimate_requires_some_history()
    {
        Assert.Throws<InvalidOperationException>(() => WaterBillingRules.AverageUse(Array.Empty<decimal>()));
    }

    [Fact]
    public void Charge_rounds_to_cents()
    {
        Assert.Equal(12.35m, WaterBillingRules.Charge(2.5m, 4.938m));
    }

    [Fact]
    public void Lower_reading_requires_reset_flag()
    {
        Assert.False(WaterBillingRules.IsValidReading(9m, 10m, false));
        Assert.True(WaterBillingRules.IsValidReading(9m, 10m, true));
        Assert.False(WaterBillingRules.IsValidReading(-1m, 10m, true));
    }
}

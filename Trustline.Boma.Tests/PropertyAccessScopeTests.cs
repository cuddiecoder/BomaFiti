using Microsoft.EntityFrameworkCore;
using Trustline.Boma.Data;
using Xunit;

namespace Trustline.Boma.Tests;

public sealed class PropertyAccessScopeTests
{
    [Fact]
    public void Scoped_property_queries_build_sql_for_related_boma_records()
    {
        var options = new DbContextOptionsBuilder<BomaDbContext>()
            .UseNpgsql("Host=localhost;Database=bomafiti_scope_test;Username=test;Password=test")
            .Options;
        var scope = new TestPropertyScope(true, [12, 19]);
        using var db = new BomaDbContext(options, propertyScope: scope);

        Assert.Contains("WHERE", db.Properties.ToQueryString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", db.Tenants.ToQueryString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", db.Leases.ToQueryString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", db.Invoices.ToQueryString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", db.Payments.ToQueryString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", db.PaymentAllocations.ToQueryString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", db.WaterBills.ToQueryString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", db.WaterMeterReadings.ToQueryString(), StringComparison.OrdinalIgnoreCase);
    }

    private sealed record TestPropertyScope(bool IsRestricted, int[] PropertyIds) : IPropertyAccessScope;
}

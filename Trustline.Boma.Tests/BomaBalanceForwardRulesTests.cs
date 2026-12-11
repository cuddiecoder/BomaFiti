using Trustline.Boma.Services;
using Xunit;

namespace Trustline.Boma.Tests;

public class BomaBalanceForwardRulesTests
{
    [Fact]
    public void Carries_arrears_and_applies_unallocated_payment_credit()
    {
        var balance = BomaBalanceForwardRules.Calculate(
            new[] { 25000m, 0m, -500m },
            new[] { 2000m, 0m });

        Assert.Equal(25000m, balance.Arrears);
        Assert.Equal(2500m, balance.Credit);
        Assert.Equal(22500m, balance.Net);
        Assert.Equal(51900m, balance.TotalDue(29400m));
    }

    [Fact]
    public void Carries_credit_forward_when_previous_payments_exceed_old_balances()
    {
        var balance = BomaBalanceForwardRules.Calculate(
            new[] { 1000m },
            new[] { 4000m });

        Assert.Equal(1000m, balance.Arrears);
        Assert.Equal(4000m, balance.Credit);
        Assert.Equal(-3000m, balance.Net);
        Assert.Equal(0m, balance.TotalDue(3000m));
    }

    [Fact]
    public void Does_not_carry_void_invoice_balances_when_projection_contains_zeroed_rows()
    {
        var balance = BomaBalanceForwardRules.Calculate(
            new[] { 0m },
            Array.Empty<decimal>());

        Assert.Equal(0m, balance.Net);
    }
}

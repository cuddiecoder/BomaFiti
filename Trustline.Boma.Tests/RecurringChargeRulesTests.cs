using Trustline.Boma.Models;
using Trustline.Boma.Services;
using BomaFiti.Services.Boma;
using Xunit;

namespace Trustline.Boma.Tests;

public sealed class RecurringChargeRulesTests
{
    [Fact]
    public void Bank_csv_reader_handles_quoted_commas_escaped_quotes_and_newlines()
    {
        var rows = BankStatementCsvReader.Read("Date,Description,Reference\r\n2026-12-01,\"Rent, Block A\",\"TX\"\"42\"\r\n2026-12-02,\"Two lines\ncontinued\",TY\r\n");

        Assert.Equal(3, rows.Count);
        Assert.Equal("Rent, Block A", rows[1][1]);
        Assert.Equal("TX\"42", rows[1][2]);
        Assert.Equal("Two lines\ncontinued", rows[2][1]);
    }

    [Fact]
    public void Bank_csv_reader_rejects_unterminated_quotes_and_excess_rows()
    {
        Assert.Throws<InvalidDataException>(() => BankStatementCsvReader.Read("a,b\n\"unfinished"));
        Assert.Throws<InvalidDataException>(() => BankStatementCsvReader.Read("a,b\n1,2\n3,4", maxRows: 1));
    }

    [Fact]
    public void Lease_assignment_overrides_property_and_company_defaults()
    {
        var assignments = new[]
        {
            new ChargeTypeAssignment { Id = 1, ChargeTypeId = 4, AppliesCompanyWide = true, Amount = 100 },
            new ChargeTypeAssignment { Id = 2, ChargeTypeId = 4, PropertyId = 12, Amount = 200 },
            new ChargeTypeAssignment { Id = 3, ChargeTypeId = 4, LeaseId = 8, Amount = 300 }
        };

        var resolved = RecurringChargeRules.Resolve(assignments, 12, 22, 8, null,
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Single(resolved);
        Assert.Equal(300, resolved[0].Amount);
    }

    [Fact]
    public void Lease_exclusion_suppresses_a_broader_assignment()
    {
        var assignments = new[]
        {
            new ChargeTypeAssignment { Id = 1, ChargeTypeId = 3, PropertyId = 12, Amount = 450 },
            new ChargeTypeAssignment { Id = 2, ChargeTypeId = 3, LeaseId = 8, IsExcluded = true }
        };

        var resolved = RecurringChargeRules.Resolve(assignments, 12, 22, 8, null,
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Single(resolved);
        Assert.True(resolved[0].IsExcluded);
    }

    [Fact]
    public void Assignment_outside_effective_month_is_ignored()
    {
        var assignments = new[]
        {
            new ChargeTypeAssignment { Id = 1, ChargeTypeId = 3, PropertyId = 12, Amount = 450,
                EffectiveFrom = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc) }
        };

        var resolved = RecurringChargeRules.Resolve(assignments, 12, 22, 8, null,
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Empty(resolved);
    }

    [Fact]
    public void Block_assignment_applies_only_to_units_in_that_block()
    {
        var assignments = new[] { new ChargeTypeAssignment { Id = 1, ChargeTypeId = 6, BlockId = 9, Amount = 500 } };
        Assert.Single(RecurringChargeRules.Resolve(assignments, 12, 22, 8, 9, DateTime.UtcNow));
        Assert.Empty(RecurringChargeRules.Resolve(assignments, 12, 22, 8, 10, DateTime.UtcNow));
    }
}

using Trustline.Boma.Services;
using Xunit;

namespace Trustline.Boma.Tests;

public class BomaSmsTextTests
{
    [Fact]
    public void Balance_snapshot_subtracts_existing_and_new_credits_from_invoice_debt()
    {
        var balance = BomaPaymentBalanceRules.AfterPayment(
            new[] { 3000m, 2000m }, new[] { 1000m }, 500m);
        Assert.Equal(3500m, balance);
    }

    [Fact]
    public void Balance_snapshot_can_show_credit_after_overpayment()
    {
        var balance = BomaPaymentBalanceRules.AfterPayment(
            new[] { 0m }, new[] { 1000m }, 2500m);
        Assert.Equal(-3500m, balance);
    }

    [Fact]
    public void Payment_receipt_shows_amount_balance_and_only_two_names()
    {
        var result = BomaPaymentReceiptText.Build("Dominic Mbaluka Ngugi", "REC-2026-0042",
            8000m, new DateTime(2026, 11, 24), 21400m, "SJK3H5N8QW");

        Assert.Contains("Dominic Mbaluka", result);
        Assert.DoesNotContain("Ngugi", result);
        Assert.Contains("KSh 8,000.00 received 24 Nov 2026", result);
        Assert.Contains("Balance due: KSh 21,400.00", result);
    }

    [Fact]
    public void Payment_receipt_reports_credit_after_an_overpayment()
    {
        var result = BomaPaymentReceiptText.Build("Tenant", "REC-2026-0043",
            10000m, new DateTime(2026, 11, 24), -3500m);

        Assert.Contains("Account credit: KSh 3,500.00", result);
    }

    [Fact]
    public void Payment_line_replaces_house_number_placeholder_case_insensitively()
    {
        var result = BomaSmsText.FormatPaymentLine(
            "Paybill 542542, Account: {{hse number}}",
            "Dominic Mbaluka Ngugi", "A3", "Riverside Apartments", "INV-2026-0004", "November 2026", "0181954264");

        Assert.Equal("Paybill 542542, Account: A3", result);
    }

    [Fact]
    public void Email_payment_instructions_expand_house_number_without_sms_length_limit()
    {
        var result = BomaSmsText.FormatPaymentInstructions(
            "Paybill 542542, Account: {{hse number}} " + new string('x', 180),
            "Dominic Mbaluka", "A3", "Riverside Apartments", "INV-2026-0004", "November 2026", "0181954264");

        Assert.StartsWith("Paybill 542542, Account: A3 ", result);
        Assert.DoesNotContain("{{hse number}}", result);
        Assert.True(result.Length > 160);
    }

    [Fact]
    public void Invoice_sms_is_concise_and_shows_readings_balance_and_payment_details()
    {
        var result = BomaSmsText.Build(new BomaSmsText.InvoiceDetails(
            "Dominic Mbaluka Ngugi", "A3", "Riverside Apartments", "Boma Fiti", "INV-2026-0004",
            new DateTime(2026, 11, 1), new DateTime(2026, 11, 24),
            25000m, 456m, 478m, 22m, 200m, 4400m, false,
            0m, 29400m, 0m, 29400m, 25000m,
            "Paybill 542542, Account: {{hse number}}", "0181954264"));

        Assert.Contains("BOMA FITI (KSh) | INV-2026-0004 | Nov 2026", result);
        Assert.Contains("Dominic Mbaluka | Hse No. A3", result);
        Assert.DoesNotContain("Ngugi", result);
        Assert.Contains("Rent 25,000.00", result);
        Assert.Contains("Water P.R. 456 C.R. 478; 22u x 200.00 = 4,400.00", result);
        Assert.Contains("Invoice 29,400.00 | Paid 0.00 | Balance 29,400.00", result);
        Assert.Contains("B/F 25,000.00 | Total due 54,400.00", result);
        Assert.Contains("Account: A3", result);
        Assert.Contains("Help 0181954264", result);
        Assert.DoesNotContain("{{hse number}}", result);
        Assert.True(result.Length < 320, $"Expected concise SMS body; got {result.Length} characters.");
    }

    [Fact]
    public void Invoice_sms_shows_brought_forward_credit_separately()
    {
        var result = BomaSmsText.Build(new BomaSmsText.InvoiceDetails(
            "Tenant", "A3", "Riverside", "Boma Fiti", "INV-2026-0005",
            new DateTime(2026, 11, 1), new DateTime(2026, 11, 24),
            10000m, 100m, 110m, 10m, 100m, 1000m, false,
            0m, 11000m, 0m, 11000m, -3000m,
            "Paybill 542542, A/C {{hse number}}", "0181954264"));

        Assert.Contains("B/F credit 3,000.00 | Total due 8,000.00", result);
    }
}

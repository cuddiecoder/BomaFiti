using System;
using System.Globalization;
using System.Linq;

namespace Trustline.Boma.Services;

public static class BomaPaymentReceiptText
{
    public static string Build(string tenantName, string receiptNumber, decimal amount, DateTime receivedDate,
        decimal? balanceAfterPayment, string? externalReference = null)
    {
        var ci = CultureInfo.InvariantCulture;
        var firstTwoNames = string.Join(" ", (tenantName ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2));
        var balanceText = balanceAfterPayment is null
            ? "Balance at receipt: unavailable for this historical payment"
            : balanceAfterPayment > 0
                ? $"Balance due: KSh {balanceAfterPayment.Value.ToString("N2", ci)}"
                : balanceAfterPayment < 0
                    ? $"Account credit: KSh {Math.Abs(balanceAfterPayment.Value).ToString("N2", ci)}"
                    : "Balance due: KSh 0.00";

        var reference = string.IsNullOrWhiteSpace(externalReference) ? string.Empty : $" | Ref {externalReference.Trim()}";
        return $"BOMA FITI PAYMENT RECEIPT | {receiptNumber}\n" +
               $"{firstTwoNames} | KSh {amount.ToString("N2", ci)} received {receivedDate:dd MMM yyyy}{reference}\n" +
               balanceText;
    }
}

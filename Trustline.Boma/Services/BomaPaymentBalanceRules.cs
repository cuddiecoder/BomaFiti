using System.Collections.Generic;
using System.Linq;

namespace Trustline.Boma.Services;

public static class BomaPaymentBalanceRules
{
    /// <summary>Net balance immediately after posting a payment: positive is owed, negative is tenant credit.</summary>
    public static decimal AfterPayment(IEnumerable<decimal> openInvoiceBalances,
        IEnumerable<decimal> existingUnappliedCredits, decimal newUnappliedCredit) =>
        openInvoiceBalances.Sum(balance => decimal.Max(0m, balance))
        - existingUnappliedCredits.Sum(credit => decimal.Max(0m, credit))
        - decimal.Max(0m, newUnappliedCredit);
}

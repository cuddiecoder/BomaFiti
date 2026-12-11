using System;
using System.Collections.Generic;
using System.Linq;

namespace Trustline.Boma.Services
{
    public sealed record BomaBalanceForward(decimal Arrears, decimal Credit)
    {
        public decimal Net => Arrears - Credit;

        public decimal TotalDue(decimal currentInvoiceBalance) => currentInvoiceBalance + Net;
    }

    public static class BomaBalanceForwardRules
    {
        /// <summary>
        /// Calculates the account balance carried into an invoice. Positive prior invoice
        /// balances are arrears; negative invoice balances and unapplied posted payments are credits.
        /// </summary>
        public static BomaBalanceForward Calculate(
            IEnumerable<decimal> previousInvoiceBalances,
            IEnumerable<decimal> unappliedPostedPayments)
        {
            var invoiceBalances = previousInvoiceBalances.ToList();
            var arrears = invoiceBalances.Where(balance => balance > 0).Sum();
            var invoiceCredits = invoiceBalances.Where(balance => balance < 0).Sum(balance => Math.Abs(balance));
            var paymentCredits = unappliedPostedPayments.Where(credit => credit > 0).Sum();

            return new BomaBalanceForward(arrears, invoiceCredits + paymentCredits);
        }
    }
}

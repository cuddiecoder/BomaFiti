using System;
using Trustline.Shop.Models;

namespace Trustline.Shop
{
    /// <summary>
    /// Computes an order's totals from its lines.
    ///
    /// CENTRALISED DELIBERATELY. Totals appear on the screen, on four
    /// documents, and in the database. Calculating them in more than one place
    /// is how a quotation ends up disagreeing with the invoice that follows
    /// it - and the customer holds a PDF, so the system loses that argument.
    ///
    /// Rounding is applied PER LINE rather than once at the end. Rounding only
    /// the total means the printed line values do not sum to the printed
    /// total, which looks like an error to anyone checking the arithmetic -
    /// and someone always checks.
    /// </summary>
    public static class OrderCalculator
    {
        public static void Recalculate(Order order)
        {
            decimal subtotal = 0m;
            decimal vat = 0m;

            foreach (var line in order.Lines)
            {
                line.LineSubtotalExVat = Math.Round(line.UnitPriceExVat * line.Quantity, 2);
                line.LineVatAmount = Math.Round(line.LineSubtotalExVat * (line.VatRate / 100m), 2);
                line.LineTotalIncVat = line.LineSubtotalExVat + line.LineVatAmount;

                subtotal += line.LineSubtotalExVat;
                vat += line.LineVatAmount;
            }

            // Discount reduces the taxable amount, so VAT is reduced in
            // proportion rather than charged on money nobody paid. Applied as
            // a ratio because the discount is against the whole order, not any
            // particular line.
            if (order.DiscountAmount > 0 && subtotal > 0)
            {
                var ratio = Math.Min(1m, order.DiscountAmount / subtotal);
                vat -= Math.Round(vat * ratio, 2);
            }

            order.SubtotalExVat = subtotal;
            // Shipping is currently treated as VAT-exempt. Keep it in the
            // total without adding it to the taxable amount.
            order.VatAmount = Math.Max(0m, vat);
            order.TotalIncVat = Math.Max(0m,
                subtotal - order.DiscountAmount + order.DeliveryCharge + order.VatAmount);
        }
    }
}

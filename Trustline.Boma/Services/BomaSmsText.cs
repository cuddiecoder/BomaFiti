using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace Trustline.Boma.Services
{
    /// <summary>
    /// The wording of the invoice SMS. The real send and the billing preview both use
    /// this one method, so a preview always shows exactly what a tenant will receive.
    /// </summary>
    public static class BomaSmsText
    {
        public sealed record InvoiceDetails(
            string TenantName,
            string UnitNumber,
            string PropertyName,
            string SenderName,
            string InvoiceNumber,
            DateTime PeriodStart,
            DateTime DueDate,
            decimal Rent,
            decimal WaterPreviousReading,
            decimal WaterCurrentReading,
            decimal WaterUnits,
            decimal WaterRate,
            decimal WaterAmount,
            bool WaterEstimated,
            decimal OtherCharges,
            decimal InvoiceTotal,
            decimal AmountPaid,
            decimal BalanceDue,
            decimal BalanceBroughtForward,
            string? PaymentLine,
            string? HelpPhone);

        public static string Build(InvoiceDetails invoice)
        {
            var ci = CultureInfo.InvariantCulture;
            var name = Clean(string.Join(" ", invoice.TenantName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2)), 30);
            var unit = Clean(invoice.UnitNumber, 20);
            var sender = Clean(invoice.SenderName, 30);
            var month = invoice.PeriodStart.ToString("MMM yyyy", ci);
            var water = invoice.WaterEstimated
                ? $"Water est. {invoice.WaterUnits.ToString("0.##", ci)}u x {invoice.WaterRate.ToString("N2", ci)} = {invoice.WaterAmount.ToString("N2", ci)}"
                : $"Water P.R. {invoice.WaterPreviousReading.ToString("0.##", ci)} C.R. {invoice.WaterCurrentReading.ToString("0.##", ci)}; {invoice.WaterUnits.ToString("0.##", ci)}u x {invoice.WaterRate.ToString("N2", ci)} = {invoice.WaterAmount.ToString("N2", ci)}";

            var text = $"{sender.ToUpperInvariant()} (KSh) | {invoice.InvoiceNumber} | {month}\n" +
                       $"{name} | Hse No. {unit}\n" +
                       $"Rent {invoice.Rent.ToString("N2", ci)}; {water}";
            if (invoice.OtherCharges != 0)
                text += $"; Other {invoice.OtherCharges.ToString("N2", ci)}";

            text += $"\nInvoice {invoice.InvoiceTotal.ToString("N2", ci)} | Paid {invoice.AmountPaid.ToString("N2", ci)} | Balance {invoice.BalanceDue.ToString("N2", ci)}";

            var totalDue = invoice.BalanceDue + invoice.BalanceBroughtForward;
            if (invoice.BalanceBroughtForward > 0)
                text += $"\nB/F {invoice.BalanceBroughtForward.ToString("N2", ci)}";
            else if (invoice.BalanceBroughtForward < 0)
                text += $"\nB/F credit {Math.Abs(invoice.BalanceBroughtForward).ToString("N2", ci)}";

            text += totalDue >= 0
                ? $" | Total due {totalDue.ToString("N2", ci)}"
                : $" | Credit {Math.Abs(totalDue).ToString("N2", ci)}";
            text += $" | Due {invoice.DueDate.ToString("dd MMM", ci)}";

            var pay = FormatPaymentLine(invoice.PaymentLine, invoice.TenantName, invoice.UnitNumber,
                invoice.PropertyName, invoice.InvoiceNumber, month, invoice.HelpPhone);
            if (!string.IsNullOrWhiteSpace(pay)) text += $"\n{pay}";
            if (!string.IsNullOrWhiteSpace(invoice.HelpPhone) &&
                (invoice.PaymentLine?.Contains("{{helpline}}", StringComparison.OrdinalIgnoreCase) != true))
            {
                text += " | Help " + Clean(invoice.HelpPhone, 30);
            }
            return text;
        }

        public static string FormatPaymentLine(string? paymentLine, string? tenantName, string? unitNumber,
            string? propertyName, string? invoiceNumber, string? month, string? helpPhone)
        {
            if (string.IsNullOrWhiteSpace(paymentLine)) return string.Empty;
            return Clean(FormatPaymentInstructions(paymentLine, tenantName, unitNumber,
                propertyName, invoiceNumber, month, helpPhone), 160);
        }

        public static string FormatPaymentInstructions(string? instructions, string? tenantName, string? unitNumber,
            string? propertyName, string? invoiceNumber, string? month, string? helpPhone)
        {
            if (string.IsNullOrWhiteSpace(instructions)) return string.Empty;
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["name"] = tenantName ?? string.Empty,
                ["hseno"] = unitNumber ?? string.Empty,
                ["hse number"] = unitNumber ?? string.Empty,
                ["house number"] = unitNumber ?? string.Empty,
                ["unit"] = unitNumber ?? string.Empty,
                ["property"] = propertyName ?? string.Empty,
                ["invoice"] = invoiceNumber ?? string.Empty,
                ["month"] = month ?? string.Empty,
                ["helpline"] = helpPhone ?? string.Empty
            };
            return Regex.Replace(instructions.Trim(), @"\{\{\s*([^{}]+?)\s*\}\}", match =>
            {
                var key = match.Groups[1].Value.Trim();
                return values.TryGetValue(key, out var value) ? value : match.Value;
            }, RegexOptions.IgnoreCase);
        }

        public static string Build(
            string tenantName,
            string unitNumber,
            string senderName,
            string invoiceNumber,
            DateTime periodStart,
            decimal total,
            DateTime dueDate,
            decimal previousBalance,
            string? paymentLine)
        {
            var ci = CultureInfo.InvariantCulture;

            var pay = string.IsNullOrWhiteSpace(paymentLine)
                ? "Contact the office for payment details."
                : paymentLine.Trim();

            var text =
                $"Dear {Clean(tenantName, 30)}, House Number {Clean(unitNumber, 20)}, " +
                $"{Clean(senderName, 30)}: Invoice {invoiceNumber} for {periodStart.ToString("MMM yyyy", ci)}. " +
                $"Total KSh {total.ToString("N2", ci)}, due {dueDate.ToString("dd MMM", ci)}.";

            if (previousBalance > 0)
            {
                text += $" Previous balance KSh {previousBalance.ToString("N2", ci)}." +
                        $" Total due KSh {(total + previousBalance).ToString("N2", ci)}.";
            }

            return text + " " + pay;
        }

        /// <summary>
        /// How many SMS the text costs. An approximation: plain text is 160 characters for one
        /// SMS and 153 each when it needs several; anything else drops to 70 and 67.
        /// </summary>
        public static int Segments(string text)
        {
            var plain = true;
            foreach (var c in text)
            {
                if (c > 126) { plain = false; break; }
            }

            var single = plain ? 160 : 70;
            var multi = plain ? 153 : 67;

            return text.Length <= single ? 1 : (int)Math.Ceiling(text.Length / (double)multi);
        }

        // One tidy line of text: no stray spaces or line breaks, and not absurdly long.
        private static string Clean(string? value, int max)
        {
            var t = Regex.Replace((value ?? string.Empty).Trim(), @"\s+", " ");
            return t.Length > max ? t.Substring(0, max).TrimEnd() : t;
        }
    }
}

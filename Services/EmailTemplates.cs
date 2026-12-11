using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Trustline.Boma.Models;
using Trustline.Boma.Services;

namespace BomaFiti.Services
{
    /// <summary>
    /// Email bodies live here rather than being built inline in
    /// controllers - keeps the wording/branding in one place and makes
    /// each caller a single readable line.
    /// </summary>
    public static class EmailTemplates
    {
        private const string BrandColor = "#0A4D8C";

        private static string Wrap(string headline, string innerHtml)
        {
            return $@"
<div style=""font-family:-apple-system,Segoe UI,Roboto,Helvetica,Arial,sans-serif;background:#F1F5F9;padding:32px 16px;"">
  <div style=""max-width:520px;margin:0 auto;background:#ffffff;border-radius:12px;overflow:hidden;border:1px solid #E2E8F0;"">
    <div style=""background:{BrandColor};padding:20px 28px;"">
      <div style=""color:#ffffff;font-size:17px;font-weight:700;"">Boma Fiti</div>
    </div>
    <div style=""padding:28px;"">
      <h1 style=""margin:0 0 16px;font-size:19px;color:#1F2937;"">{headline}</h1>
      {innerHtml}
    </div>
    <div style=""padding:16px 28px;border-top:1px solid #E2E8F0;color:#6B7280;font-size:12px;"">
      This is an automated message from Boma Fiti.
    </div>
  </div>
</div>";
        }

        public static (string Subject, string Html, string PlainText) TenantInvitation(
            string fullName, string passwordSetupUrl)
        {
            var subject = "Set up your Boma Fiti tenant portal";
            var html = Wrap($"Welcome, {WebUtility.HtmlEncode(fullName)}",
                $@"<p style=""color:#374151;line-height:1.7;font-size:14px;"">
                     Your property manager has invited you to the Boma Fiti tenant portal. Use the secure link below to set your password and view your tenancy account.
                   </p>
                   <p style=""margin:20px 0;"">
                     <a href=""{WebUtility.HtmlEncode(passwordSetupUrl)}"" style=""display:inline-block;background:{BrandColor};color:#ffffff;text-decoration:none;padding:11px 22px;border-radius:8px;font-size:14px;font-weight:600;"">Set up my account</a>
                   </p>
                   <p style=""color:#6B7280;line-height:1.7;font-size:13px;"">
                     This link expires. If you were not expecting an invitation, contact your property manager.
                   </p>");
            var plain = $"Welcome, {fullName}\n\nYour property manager invited you to the Boma Fiti tenant portal. Set your password here:\n{passwordSetupUrl}\n\nIf you were not expecting an invitation, contact your property manager.";
            return (subject, html, plain);
        }

        public static (string Subject, string Html, string PlainText) NewAccount(
            string fullName, string companyName, string email, string passwordSetupUrl)
        {
            var subject = $"Set up your {companyName} account on Boma Fiti";

            var html = Wrap($"Welcome, {WebUtility.HtmlEncode(fullName)}",
                $@"<p style=""color:#374151;line-height:1.7;font-size:14px;"">
                     An account has been created for you on Boma Fiti for <strong>{WebUtility.HtmlEncode(companyName)}</strong>.
                   </p>
                   <div style=""background:#F8FAFC;border:1px solid #E2E8F0;border-radius:8px;padding:16px;margin:20px 0;"">
                     <p style=""margin:0;font-size:13px;color:#374151;""><strong>Email:</strong> {WebUtility.HtmlEncode(email)}</p>
                   </div>
                   <p style=""margin:20px 0;"">
                     <a href=""{WebUtility.HtmlEncode(passwordSetupUrl)}"" style=""display:inline-block;background:{BrandColor};color:#ffffff;text-decoration:none;padding:11px 22px;border-radius:8px;font-size:14px;font-weight:600;"">Set up your password</a>
                   </p>
                   <p style=""color:#6B7280;line-height:1.7;font-size:13px;"">
                     This secure link expires. If you were not expecting an account, contact your Boma Fiti administrator.
                   </p>");

            var plain = $@"Welcome, {fullName}

An account has been created for you on Boma Fiti for {companyName}.

Email: {email}
Set up your password: {passwordSetupUrl}

This secure link expires. If you were not expecting an account, contact your Boma Fiti administrator.";

            return (subject, html, plain);
        }

        public static (string Subject, string Html, string PlainText) PasswordReset(
            string fullName, string resetUrl)
        {
            var subject = "Reset your Boma Fiti password";

            var html = Wrap("Password reset request",
                $@"<p style=""color:#374151;line-height:1.7;font-size:14px;"">
                     Hi {WebUtility.HtmlEncode(fullName)}, we received a request to reset your Boma Fiti password.
                   </p>
                   <p style=""margin:20px 0;"">
                     <a href=""{resetUrl}"" style=""display:inline-block;background:{BrandColor};color:#ffffff;text-decoration:none;padding:11px 22px;border-radius:8px;font-size:14px;font-weight:600;"">Reset Password</a>
                   </p>
                   <p style=""color:#6B7280;line-height:1.7;font-size:13px;"">
                     This link expires shortly. If you did not request this, you can safely ignore this email - your password will not change.
                   </p>");

            var plain = $@"Password reset request

Hi {fullName}, we received a request to reset your Boma Fiti password.

Reset your password: {resetUrl}

This link expires shortly. If you did not request this, you can safely ignore this email - your password will not change.";

            return (subject, html, plain);
        }

        public static (string Subject, string Html, string PlainText) PasswordChangedByAdmin(
            string fullName, string email, string tempPassword, string loginUrl)
        {
            var subject = "Your Boma Fiti password has been reset";

            var html = Wrap("Your password was reset",
                $@"<p style=""color:#374151;line-height:1.7;font-size:14px;"">
                     Hi {WebUtility.HtmlEncode(fullName)}, a Boma Fiti administrator has reset your password. Your previous password no longer works.
                   </p>
                   <div style=""background:#F8FAFC;border:1px solid #E2E8F0;border-radius:8px;padding:16px;margin:20px 0;"">
                     <p style=""margin:0 0 8px;font-size:13px;color:#374151;""><strong>Email:</strong> {email}</p>
                     <p style=""margin:0;font-size:13px;color:#374151;""><strong>New temporary password:</strong>
                       <code style=""background:#ffffff;border:1px solid #E2E8F0;border-radius:4px;padding:2px 6px;"">{tempPassword}</code>
                     </p>
                   </div>
                   <p style=""margin:20px 0;"">
                     <a href=""{loginUrl}"" style=""display:inline-block;background:{BrandColor};color:#ffffff;text-decoration:none;padding:11px 22px;border-radius:8px;font-size:14px;font-weight:600;"">Sign In</a>
                   </p>
                   <p style=""color:#6B7280;line-height:1.7;font-size:13px;"">
                     Please change this password immediately after signing in.
                   </p>");

            var plain = $@"Your password was reset

Hi {fullName}, a Boma Fiti administrator has reset your password. Your previous password no longer works.

Email: {email}
New temporary password: {tempPassword}

Sign in: {loginUrl}

Please change this password immediately after signing in.";

            return (subject, html, plain);
        }

        public static (string Subject, string Html, string PlainText) BomaInvoice(
            string tenantName,
            string propertyName,
            string unitNumber,
            string companyName,
            string invoiceNumber,
            DateTime period,
            DateTime dueDate,
            decimal rent,
            decimal waterPreviousReading,
            decimal waterCurrentReading,
            decimal waterUnits,
            decimal waterRate,
            decimal waterAmount,
            bool waterEstimated,
            IReadOnlyCollection<InvoiceLine> lines,
            decimal charges,
            decimal total,
            decimal paid,
            decimal arrearsBroughtForward,
            decimal creditBroughtForward,
            decimal deposit,
            string? paymentInstructions,
            string? helpPhone)
        {
            var month = period.ToString("MMMM yyyy");
            var subject = $"Invoice {invoiceNumber} for {month}";
            var pay = string.IsNullOrWhiteSpace(paymentInstructions)
                ? "Contact the property manager for payment instructions."
                : paymentInstructions.Trim();
            var help = string.IsNullOrWhiteSpace(helpPhone) ? "Contact your property manager" : helpPhone.Trim();
            var otherLines = lines
                .Where(line => line.LineType != InvoiceLineType.Rent && line.LineType != InvoiceLineType.Water)
                .OrderBy(line => line.SortOrder)
                .ToList();

            string Money(decimal amount) => "KSh " + amount.ToString("N2");
            string E(string? value) => WebUtility.HtmlEncode(value ?? "");
            string WaterDescription() => waterEstimated
                ? $"Estimated water ({waterUnits:N2} units x {Money(waterRate)})"
                : $"Water ({waterPreviousReading:N2} to {waterCurrentReading:N2}; {waterUnits:N2} units x {Money(waterRate)})";
            var otherRowsHtml = otherLines.Count == 0
                ? $"<tr><td style=\"padding:8px 0;border-bottom:1px solid #E2E8F0;\">Other charges</td><td style=\"padding:8px 0;border-bottom:1px solid #E2E8F0;text-align:right;\">{Money(charges)}</td></tr>"
                : string.Join("", otherLines.Select(line =>
                    $"<tr><td style=\"padding:8px 0;border-bottom:1px solid #E2E8F0;\">{E(line.Description)}</td><td style=\"padding:8px 0;border-bottom:1px solid #E2E8F0;text-align:right;\">{Money(line.Amount)}</td></tr>"));
            var otherLinesPlain = otherLines.Count == 0
                ? $"Other charges: {Money(charges)}"
                : string.Join(Environment.NewLine, otherLines.Select(line => $"{line.Description}: {Money(line.Amount)}"));
            var paymentHtml = E(pay).Replace("\r\n", "\n").Replace("\n", "<br>");
            var balance = total - paid;
            var balanceBroughtForward = arrearsBroughtForward - creditBroughtForward;
            var totalDue = balance + balanceBroughtForward;
            var balanceForwardRows = new List<string>();
            if (arrearsBroughtForward > 0)
                balanceForwardRows.Add($"<tr><td style=\"padding:8px 0;\">Arrears brought forward</td><td style=\"padding:8px 0;text-align:right;\">{Money(arrearsBroughtForward)}</td></tr>");
            if (creditBroughtForward > 0)
                balanceForwardRows.Add($"<tr><td style=\"padding:8px 0;\">Credit from previous payments</td><td style=\"padding:8px 0;text-align:right;\">-{Money(creditBroughtForward)}</td></tr>");
            if (balanceForwardRows.Count == 0)
                balanceForwardRows.Add($"<tr><td style=\"padding:8px 0;\">Balance brought forward</td><td style=\"padding:8px 0;text-align:right;\">{Money(0)}</td></tr>");
            var netForwardLabel = balanceBroughtForward < 0 ? "Net brought-forward credit" : "Net balance brought forward";
            var totalDueLabel = totalDue < 0 ? "Credit after this invoice" : "Total currently due";

            var html = Wrap($"Invoice {E(invoiceNumber)}",
                $@"<p style=""color:#374151;line-height:1.7;font-size:14px;"">
                     Hi {E(tenantName)}, your invoice for <strong>{E(month)}</strong> is ready.
                   </p>
                   <p style=""color:#6B7280;line-height:1.6;font-size:13px;margin:-6px 0 18px;"">
                     {E(propertyName)}, Hse No. {E(unitNumber)}
                   </p>
                   <table style=""width:100%;border-collapse:collapse;font-size:13.5px;color:#374151;"">
                     <tr><td style=""padding:8px 0;border-bottom:1px solid #E2E8F0;"">Rent</td><td style=""padding:8px 0;border-bottom:1px solid #E2E8F0;text-align:right;"">{Money(rent)}</td></tr>
                     <tr><td style=""padding:8px 0;border-bottom:1px solid #E2E8F0;"">{E(WaterDescription())}</td><td style=""padding:8px 0;border-bottom:1px solid #E2E8F0;text-align:right;"">{Money(waterAmount)}</td></tr>
                     {otherRowsHtml}
                     <tr><td style=""padding:10px 0;font-weight:700;"">Total</td><td style=""padding:10px 0;font-weight:700;text-align:right;"">{Money(total)}</td></tr>
                     <tr><td style=""padding:8px 0;"">Payments received on this invoice</td><td style=""padding:8px 0;text-align:right;"">{Money(paid)}</td></tr>
                     <tr><td style=""padding:8px 0;"">Balance on this invoice</td><td style=""padding:8px 0;text-align:right;"">{Money(balance)}</td></tr>
                     {string.Join("", balanceForwardRows)}
                     <tr><td style=""padding:8px 0;"">{E(netForwardLabel)}</td><td style=""padding:8px 0;text-align:right;"">{(balanceBroughtForward < 0 ? "-" : "")}{Money(Math.Abs(balanceBroughtForward))}</td></tr>
                     <tr><td style=""padding:10px 0;font-weight:700;border-top:1px solid #CBD5E1;"">{E(totalDueLabel)}</td><td style=""padding:10px 0;font-weight:700;text-align:right;border-top:1px solid #CBD5E1;"">{Money(Math.Abs(totalDue))}</td></tr>
                   </table>
                   <p style=""margin:18px 0;color:#374151;font-size:14px;"">
                     <strong>Due:</strong> {dueDate:dd MMMM yyyy}
                   </p>
                   <div style=""background:#F8FAFC;border:1px solid #E2E8F0;border-radius:8px;padding:16px;margin:20px 0;color:#374151;font-size:13px;line-height:1.7;"">
                     <strong>Deposit paid:</strong> {Money(deposit)}<br>
                     {paymentHtml}<br>
                     <strong>Help line:</strong> {E(help)}
                   </div>
                   <p style=""color:#6B7280;font-size:12px;line-height:1.6;"">
                     Issued by {E(companyName)}. Please quote {E(invoiceNumber)} when paying.
                   </p>");

            var plain = $@"Hi {tenantName},

Your invoice {invoiceNumber} for {month} is ready.

{propertyName}, Hse No. {unitNumber}

Rent: {Money(rent)}
{WaterDescription()}: {Money(waterAmount)}
{otherLinesPlain}
Invoice total: {Money(total)}
Payments received on this invoice: {Money(paid)}
Balance on this invoice: {Money(balance)}
Arrears brought forward: {Money(arrearsBroughtForward)}
Credit from previous payments: {Money(creditBroughtForward)}
{netForwardLabel}: {(balanceBroughtForward < 0 ? "Credit " : "")}{Money(Math.Abs(balanceBroughtForward))}
{totalDueLabel}: {Money(Math.Abs(totalDue))}

Due: {dueDate:dd MMMM yyyy}

Deposit paid: {Money(deposit)}
{pay}
Help line: {help}

Issued by {companyName}. Please quote {invoiceNumber} when paying.";

            return (subject, html, plain);
        }

        public static (string Subject, string Html, string PlainText) BomaPaymentReceipt(
            string tenantName, string propertyName, string unitNumber, string receiptNumber,
            decimal amount, DateTime receivedDate, string method, string? reference,
            IReadOnlyCollection<PaymentAllocationLine> allocations, decimal creditHeld,
            decimal? balanceAfterPayment, string companyName)
        {
            string Money(decimal value) => "KSh " + value.ToString("N2");
            string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
            var balanceLabel = balanceAfterPayment is null ? "Balance at receipt not recorded" : balanceAfterPayment > 0
                ? $"Balance due after payment: {Money(balanceAfterPayment.Value)}"
                : balanceAfterPayment < 0
                    ? $"Account credit after payment: {Money(Math.Abs(balanceAfterPayment.Value))}"
                    : "Balance due after payment: KSh 0.00";
            var allocationHtml = allocations.Count == 0
                ? "<p>No invoice balance was outstanding. The payment is held as account credit.</p>"
                : "<ul>" + string.Join("", allocations.Select(a =>
                    $"<li>{E(a.InvoiceNumber)}: {Money(a.Amount)}</li>")) + "</ul>";
            var allocationText = allocations.Count == 0
                ? "No invoice balance was outstanding; the payment is held as credit."
                : string.Join(Environment.NewLine, allocations.Select(a => $"{a.InvoiceNumber}: {Money(a.Amount)}"));
            var refText = string.IsNullOrWhiteSpace(reference) ? "Not provided" : reference.Trim();
            var subject = $"Payment receipt {receiptNumber}";
            var html = Wrap($"Payment receipt {E(receiptNumber)}",
                $@"<p style=""color:#374151;line-height:1.7"">Hi {E(tenantName)}, we received your payment.</p>
                   <p style=""color:#64748B"">{E(propertyName)}, Hse No. {E(unitNumber)}</p>
                   <table style=""width:100%;border-collapse:collapse;color:#374151"">
                     <tr><td style=""padding:7px 0"">Amount received</td><td style=""text-align:right;font-weight:700"">{Money(amount)}</td></tr>
                     <tr><td style=""padding:7px 0"">Date</td><td style=""text-align:right"">{receivedDate:dd MMM yyyy}</td></tr>
                     <tr><td style=""padding:7px 0"">Method</td><td style=""text-align:right"">{E(method)}</td></tr>
                     <tr><td style=""padding:7px 0"">Reference</td><td style=""text-align:right"">{E(refText)}</td></tr>
                   </table>
                   <p><strong>Applied to invoices</strong></p>{allocationHtml}
                   <p>Unallocated credit from this payment: <strong>{Money(creditHeld)}</strong></p>
                   <p style=""border-top:1px solid #CBD5E1;padding-top:12px;font-weight:700"">{E(balanceLabel)}</p>
                   <p style=""color:#64748B;font-size:12px"">Issued by {E(companyName)}. Keep this receipt for your records.</p>");
            var plain = $@"Hi {tenantName}, we received your payment.

Receipt: {receiptNumber}
{propertyName}, Hse No. {unitNumber}
Amount received: {Money(amount)}
Date: {receivedDate:dd MMM yyyy}
Method: {method}
Reference: {refText}

Applied to invoices:
{allocationText}
Unallocated credit from this payment: {Money(creditHeld)}
{balanceLabel}

Issued by {companyName}. Keep this receipt for your records.";
            return (subject, html, plain);
        }
    }
}

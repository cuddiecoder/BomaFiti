using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using System;
using System.Linq;
using Trustline.Boma.Models;

namespace BomaFiti.Services.Boma;

public static class BomaPaymentReceiptPdfGenerator
{
    public static byte[] Generate(Payment payment)
    {
        var lease = payment.Lease ?? throw new InvalidOperationException("Payment is not matched to a tenant.");
        var property = lease.Unit.Property;
        var allocations = payment.Allocations.OrderBy(a => a.Invoice?.PeriodStart ?? a.WaterBill?.UsageMonth).ToList();
        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(42);
            page.DefaultTextStyle(style => style.FontSize(11).FontColor("#1E293B"));
            page.Header().Column(header =>
            {
                header.Item().Text("PAYMENT RECEIPT").FontSize(22).Bold().FontColor("#0A4D8C");
                header.Item().Text(payment.ReceiptNumber).FontSize(13).SemiBold();
                if (payment.Status != PaymentStatus.Posted)
                    header.Item().Text("REVERSED PAYMENT").FontSize(12).Bold().FontColor("#B91C1C");
            });
            page.Content().PaddingVertical(20).Column(content =>
            {
                content.Spacing(12);
                content.Item().Text($"Received from {BomaInvoicePresentation.TenantDisplayName(lease.Tenant.Name)}").Bold();
                content.Item().Text($"{property.Name} · Hse No. {lease.Unit.UnitNumber}");
                content.Item().Text($"Amount received: KSh {payment.Amount:N2}").FontSize(15).Bold();
                content.Item().Text($"Date: {payment.ReceivedDate:dd MMM yyyy}");
                content.Item().Text($"Status: {payment.Status}");
                content.Item().Text($"Method: {payment.Method}");
                content.Item().Text($"Reference: {payment.ExternalReference ?? "Not provided"}");
                content.Item().PaddingTop(8).Text("Applied to invoices").Bold().FontColor("#0A4D8C");
                if (allocations.Count == 0)
                    content.Item().Text("No invoice balance was outstanding. The payment is held as account credit.");
                else
                    foreach (var allocation in allocations)
                        content.Item().Text($"{allocation.Invoice?.InvoiceNumber ?? $"Water {allocation.WaterBill?.UsageMonth:MMM yyyy}"}: KSh {allocation.Amount:N2}");
                content.Item().Text($"Unallocated credit from this payment: KSh {payment.UnallocatedAmount:N2}");
                var balance = payment.BalanceAfterPayment;
                var balanceLine = balance is null ? "Balance at receipt not recorded for this historical payment."
                    : balance > 0 ? $"Balance due after payment: KSh {balance.Value:N2}"
                    : balance < 0 ? $"Account credit after payment: KSh {Math.Abs(balance.Value):N2}"
                    : "Balance due after payment: KSh 0.00";
                content.Item().PaddingTop(8).Text(balanceLine).Bold();
            });
            page.Footer().AlignCenter().Text($"{payment.ReceiptNumber} · Generated {DateTime.UtcNow:dd MMM yyyy HH:mm} UTC")
                .FontSize(8).FontColor("#64748B");
        })).GeneratePdf();
    }
}

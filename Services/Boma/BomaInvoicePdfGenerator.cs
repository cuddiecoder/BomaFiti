using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using System;
using Trustline.Boma.Models;
using Trustline.Boma.Services;

namespace BomaFiti.Services.Boma
{
    public static class BomaInvoicePdfGenerator
    {
        public static byte[] Generate(Invoice invoice, decimal paid, BomaCompanySettings? settings, BomaBalanceForward balanceForward)
        {
            var property = invoice.Lease.Unit.Property;
            var tenant = invoice.Lease.Tenant;
            var deposit = invoice.Lease.Deposit?.AmountPaid ?? invoice.Lease.DepositAmount;
            var helpline = BomaInvoicePresentation.HelpPhone(property, settings);
            var instructions = BomaInvoicePresentation.PaymentInstructions(property, settings, invoice, helpline);

            return Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(38);
                page.DefaultTextStyle(style => style.FontSize(10).FontColor("#1E293B"));
                page.Header().Column(header =>
                {
                    header.Item().Text("RENT INVOICE").FontSize(22).Bold().FontColor("#0A4D8C");
                    header.Item().Text($"{invoice.InvoiceNumber} · {invoice.PeriodStart:MMMM yyyy}").FontSize(12).SemiBold();
                });
                page.Content().PaddingVertical(16).Column(content =>
                {
                    content.Spacing(12);
                    content.Item().Row(row =>
                    {
                        row.RelativeItem().Column(column =>
                        {
                            column.Item().Text("BILL TO").FontSize(8).Bold().FontColor("#64748B");
                            column.Item().Text(BomaInvoicePresentation.TenantDisplayName(tenant.Name)).Bold();
                            column.Item().Text(tenant.Phone ?? "");
                            column.Item().Text(tenant.Email ?? "");
                        });
                        row.RelativeItem().Column(column =>
                        {
                            column.Item().Text("PROPERTY").FontSize(8).Bold().FontColor("#64748B");
                            column.Item().Text(property.Name).Bold();
                            column.Item().Text($"Hse No. {invoice.Lease.Unit.UnitNumber}");
                            column.Item().Text($"Issued {invoice.IssuedDate:dd MMM yyyy} · Due {invoice.DueDate:dd MMM yyyy}");
                        });
                    });

                    content.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(5);
                            columns.RelativeColumn(1.2f);
                            columns.RelativeColumn(1.5f);
                            columns.RelativeColumn(1.8f);
                        });
                        table.Header(header =>
                        {
                            HeaderCell(header.Cell(), "Description");
                            HeaderCell(header.Cell(), "Qty");
                            HeaderCell(header.Cell(), "Rate");
                            HeaderCell(header.Cell(), "Amount");
                        });
                        var waterShown = false;
                        foreach (var line in invoice.Lines.OrderBy(line => line.SortOrder))
                        {
                            if (line.LineType == InvoiceLineType.Water)
                            {
                                if (waterShown) continue;
                                waterShown = true;
                                var description = invoice.WaterEstimated
                                    ? $"Estimated water for {invoice.PeriodStart.AddMonths(-1):MMMM yyyy}"
                                    : $"Water for {invoice.PeriodStart.AddMonths(-1):MMMM yyyy}: {invoice.WaterPreviousReading:N2} to {invoice.WaterCurrentReading:N2}";
                                table.Cell().Element(BodyCell).Text(description);
                                table.Cell().Element(BodyCell).AlignRight().Text(invoice.WaterUnits.ToString("N2"));
                                table.Cell().Element(BodyCell).AlignRight().Text(Money(invoice.WaterRate));
                                table.Cell().Element(BodyCell).AlignRight().Text(Money(invoice.WaterAmount));
                            }
                            else
                            {
                                table.Cell().Element(BodyCell).Text(line.Description);
                                table.Cell().Element(BodyCell).AlignRight().Text(line.Quantity.ToString("N2"));
                                table.Cell().Element(BodyCell).AlignRight().Text(Money(line.UnitPrice));
                                table.Cell().Element(BodyCell).AlignRight().Text(Money(line.Amount));
                            }
                        }
                        if (!waterShown && invoice.WaterAmount != 0)
                        {
                            var description = invoice.WaterEstimated
                                ? $"Estimated water for {invoice.PeriodStart.AddMonths(-1):MMMM yyyy}"
                                : $"Water for {invoice.PeriodStart.AddMonths(-1):MMMM yyyy}: {invoice.WaterPreviousReading:N2} to {invoice.WaterCurrentReading:N2}";
                            table.Cell().Element(BodyCell).Text(description);
                            table.Cell().Element(BodyCell).AlignRight().Text(invoice.WaterUnits.ToString("N2"));
                            table.Cell().Element(BodyCell).AlignRight().Text(Money(invoice.WaterRate));
                            table.Cell().Element(BodyCell).AlignRight().Text(Money(invoice.WaterAmount));
                        }
                        table.Cell().ColumnSpan(3).Element(BodyCell).AlignRight().Text("Total").Bold();
                        table.Cell().Element(BodyCell).AlignRight().Text(Money(invoice.TotalAmount)).Bold();
                        table.Cell().ColumnSpan(3).Element(BodyCell).AlignRight().Text("Paid");
                        table.Cell().Element(BodyCell).AlignRight().Text(Money(paid));
                        table.Cell().ColumnSpan(3).Element(BodyCell).AlignRight().Text("Balance due").Bold();
                        table.Cell().Element(BodyCell).AlignRight().Text(Money(invoice.TotalAmount - paid)).Bold();
                        table.Cell().ColumnSpan(3).Element(BodyCell).AlignRight().Text("Arrears brought forward");
                        table.Cell().Element(BodyCell).AlignRight().Text(Money(balanceForward.Arrears));
                        table.Cell().ColumnSpan(3).Element(BodyCell).AlignRight().Text("Credit from previous payments");
                        table.Cell().Element(BodyCell).AlignRight().Text(Money(balanceForward.Credit));
                        var netForwardLabel = balanceForward.Net < 0 ? "Net brought-forward credit" : "Net balance brought forward";
                        table.Cell().ColumnSpan(3).Element(BodyCell).AlignRight().Text(netForwardLabel);
                        table.Cell().Element(BodyCell).AlignRight().Text(Money(Math.Abs(balanceForward.Net)));
                        var totalDue = balanceForward.TotalDue(invoice.TotalAmount - paid);
                        var totalDueLabel = totalDue < 0 ? "Credit after this invoice" : "Total currently due";
                        table.Cell().ColumnSpan(3).Element(BodyCell).AlignRight().Text(totalDueLabel).Bold();
                        table.Cell().Element(BodyCell).AlignRight().Text(Money(Math.Abs(totalDue))).Bold();
                    });

                    content.Item().Column(column =>
                    {
                        column.Spacing(4);
                        column.Item().Text("WATER BILL").Bold().FontColor("#0A4D8C");
                        if (invoice.WaterEstimated)
                            column.Item().Text($"Estimated · {invoice.WaterUnits:N2} units × {Money(invoice.WaterRate)} = {Money(invoice.WaterAmount)}");
                        else
                            column.Item().Text($"Previous {invoice.WaterPreviousReading:N2} · Current {invoice.WaterCurrentReading:N2} · {invoice.WaterUnits:N2} units × {Money(invoice.WaterRate)} = {Money(invoice.WaterAmount)}");
                    });

                    content.Item().Column(column =>
                    {
                        column.Spacing(4);
                        column.Item().Text("PAYMENT AND CONTACT").Bold().FontColor("#0A4D8C");
                        column.Item().Text($"Deposit paid: {Money(deposit)}");
                        foreach (var instruction in instructions.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries))
                            column.Item().Text(instruction);
                        column.Item().Text($"Help line: {helpline}");
                    });
                });
                page.Footer().AlignCenter().Text($"{invoice.InvoiceNumber} · Generated {DateTime.UtcNow:dd MMM yyyy HH:mm} UTC")
                    .FontSize(8).FontColor("#64748B");
            })).GeneratePdf();
        }

        private static void HeaderCell(IContainer container, string text) =>
            container.Background("#0A4D8C").Padding(6).DefaultTextStyle(style => style.FontColor(Colors.White).SemiBold()).Text(text);

        private static IContainer BodyCell(IContainer container) =>
            container.BorderBottom(1).BorderColor("#E2E8F0").PaddingVertical(6).PaddingHorizontal(4);

        private static string Money(decimal value) => $"KSh {value:N2}";
    }
}

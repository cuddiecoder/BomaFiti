using Microsoft.Extensions.Options;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using System;
using System.ComponentModel;
using System.IO;
using Trustline.Shop.Models;
using IContainer = QuestPDF.Infrastructure.IContainer;

namespace Trustline.Shop.Documents
{
    public interface IShopDocumentGenerator
    {
        byte[] Generate(Order order, DocumentType type, OrderPayment? payment = null);
    }

    /// <summary>
    /// Renders the four sales documents as PDFs.
    ///
    /// ONE TEMPLATE, FOUR VARIATIONS. The documents share a header, a customer
    /// block, a line table and a footer - roughly eighty per cent of the
    /// layout. Four separate templates would mean a change to the letterhead
    /// being made four times, and the fourth being forgotten.
    ///
    /// The variations that matter are handled explicitly rather than by
    /// accident:
    ///
    ///   QUOTATION    - shows a validity date; states plainly that it is not
    ///                  a demand for payment.
    ///   TAX INVOICE  - carries both parties' KRA PINs and payment
    ///                  instructions; this is the document with legal weight.
    ///   DELIVERY NOTE- shows NO PRICES AT ALL, and carries a signature block.
    ///   RECEIPT      - confirms one payment, and states the remaining balance.
    /// </summary>
    public class ShopDocumentGenerator : IShopDocumentGenerator
    {
       
        // Brand colours, matching the site's own palette rather than
        // QuestPDF's defaults so a printed document looks like it came from
        // the same organisation as the website.
        private const string Primary = "#0A4D8C";
        private const string Ink = "#1E293B";
        private const string Muted = "#64748B";
        private const string Line = "#E2E8F0";
        private const string Wash = "#F8FAFC";

      
        public byte[] Generate(Order order, DocumentType type, OrderPayment? payment = null)
        {
            // Prices are hidden on a delivery note deliberately. The document
            // travels with the goods and is signed by whoever receives them -
            // often a receptionist or storekeeper who has no business seeing
            // what the client paid.
            var showPrices = type != DocumentType.DeliveryNote;

            return Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(34);
                    page.DefaultTextStyle(t => t.FontSize(9.5f).FontColor(Ink).FontFamily(Fonts.Calibri));

                    page.Header().Element(e => ComposeHeader(e, order, type));
                    page.Content().Element(e => ComposeContent(e, order, type, payment, showPrices));
                    page.Footer().Element(e => ComposeFooter(e, type));
                });
            }).GeneratePdf();
        }

        // ==================== HEADER ====================

        private void ComposeHeader(IContainer container, Order order, DocumentType type)
        {
            container.Column(col =>
            {
                col.Item().Row(row =>
                {
                    // ---- Seller identity ----
                    row.RelativeItem().Column(c =>
                    {
                        var logoPath = ResolveLogoPath();
                        if (logoPath != null)
                        {
                            c.Item().Height(38).Image(logoPath).FitHeight();
                            c.Item().PaddingTop(6);
                        }

                        c.Item().Text(_seller.Name).FontSize(14).Bold().FontColor(Primary);

                        var address = new[]
                        {
                            _seller.AddressLine1, _seller.AddressLine2,
                            _seller.City, _seller.Country
                        }.Where(s => !string.IsNullOrWhiteSpace(s));

                        foreach (var linePart in address)
                        {
                            c.Item().Text(linePart).FontSize(8.5f).FontColor(Muted);
                        }

                        if (!string.IsNullOrWhiteSpace(_seller.Phone))
                            c.Item().Text(_seller.Phone).FontSize(8.5f).FontColor(Muted);

                        if (!string.IsNullOrWhiteSpace(_seller.Email))
                            c.Item().Text(_seller.Email).FontSize(8.5f).FontColor(Muted);

                        // The supplier PIN appears on the invoice specifically,
                        // where it is a compliance requirement rather than
                        // merely informative.
                        if (type == DocumentType.Invoice && !string.IsNullOrWhiteSpace(_seller.KraPin))
                        {
                            c.Item().PaddingTop(3).Text($"PIN: {_seller.KraPin}")
                                .FontSize(8.5f).Bold().FontColor(Ink);
                        }
                    });

                    // ---- Document title and reference ----
                    row.ConstantItem(200).AlignRight().Column(c =>
                    {
                        c.Item().Text(TitleFor(type))
                            .FontSize(19).Bold().FontColor(Primary);

                        c.Item().PaddingTop(4).Text(NumberFor(order, type))
                            .FontSize(11).Bold();

                        c.Item().PaddingTop(6).Text(DateLabelFor(order, type))
                            .FontSize(8.5f).FontColor(Muted);

                        // A quotation without an expiry is an open-ended
                        // commitment. Imported hardware prices move with the
                        // exchange rate, so the date is stated prominently
                        // rather than buried in the terms.
                        if (type == DocumentType.Quotation && order.QuotationValidUntilUtc != null)
                        {
                            c.Item().PaddingTop(3)
                                .Text($"Valid until {order.QuotationValidUntilUtc:dd MMM yyyy}")
                                .FontSize(8.5f).Bold().FontColor("#B97A08");
                        }

                        if (type == DocumentType.Invoice && order.PaymentDueUtc != null)
                        {
                            c.Item().PaddingTop(3)
                                .Text($"Due {order.PaymentDueUtc:dd MMM yyyy}")
                                .FontSize(8.5f).Bold().FontColor("#B97A08");
                        }
                    });
                });

                col.Item().PaddingTop(12).LineHorizontal(1.5f).LineColor(Primary);
            });
        }

        // ==================== CONTENT ====================

        private void ComposeContent(
            IContainer container, Order order, DocumentType type,
            OrderPayment? payment, bool showPrices)
        {
            container.PaddingVertical(14).Column(col =>
            {
                col.Item().Element(e => ComposeParties(e, order, type));

                col.Item().PaddingTop(14).Element(e => ComposeLines(e, order, showPrices));

                if (showPrices)
                {
                    col.Item().PaddingTop(10).Element(e => ComposeTotals(e, order, type));
                }

                if (type == DocumentType.Receipt && payment != null)
                {
                    col.Item().PaddingTop(14).Element(e => ComposePaymentBlock(e, order, payment));
                }

                if (type == DocumentType.Invoice)
                {
                    col.Item().PaddingTop(14).Element(ComposeBankDetails);
                }

                if (type == DocumentType.DeliveryNote)
                {
                    col.Item().PaddingTop(24).Element(ComposeSignatureBlock);
                }

                if (!string.IsNullOrWhiteSpace(order.Notes))
                {
                    col.Item().PaddingTop(14).Column(c =>
                    {
                        c.Item().Text("Notes").FontSize(9).Bold();
                        c.Item().PaddingTop(3).Text(order.Notes).FontSize(8.5f).FontColor(Muted);
                    });
                }
            });
        }

        private void ComposeParties(IContainer container, Order order, DocumentType type)
        {
            container.Row(row =>
            {
                row.RelativeItem().Background(Wash).Padding(11).Column(c =>
                {
                    c.Item().Text(type == DocumentType.DeliveryNote ? "DELIVER TO" : "BILL TO")
                        .FontSize(7.5f).Bold().FontColor(Muted).LetterSpacing(0.06f);

                    var customer = order.Customer;

                    c.Item().PaddingTop(4)
                        .Text(customer.Organisation ?? customer.Name).FontSize(10.5f).Bold();

                    if (!string.IsNullOrWhiteSpace(customer.Organisation))
                        c.Item().Text($"Attn: {customer.Name}").FontSize(8.5f).FontColor(Muted);

                    // The delivery note shows where the goods actually went,
                    // which is not always where the invoice is addressed.
                    if (type == DocumentType.DeliveryNote)
                    {
                        foreach (var part in new[]
                        {
                            order.DeliveryAddressLine1, order.DeliveryAddressLine2, order.DeliveryCity
                        }.Where(s => !string.IsNullOrWhiteSpace(s)))
                        {
                            c.Item().Text(part).FontSize(8.5f).FontColor(Muted);
                        }

                        if (!string.IsNullOrWhiteSpace(order.DeliveryContactPhone))
                            c.Item().Text(order.DeliveryContactPhone).FontSize(8.5f).FontColor(Muted);
                    }
                    else
                    {
                        foreach (var part in new[]
                        {
                            customer.AddressLine1, customer.AddressLine2, customer.City, customer.Country
                        }.Where(s => !string.IsNullOrWhiteSpace(s)))
                        {
                            c.Item().Text(part).FontSize(8.5f).FontColor(Muted);
                        }

                        if (!string.IsNullOrWhiteSpace(customer.Email))
                            c.Item().Text(customer.Email).FontSize(8.5f).FontColor(Muted);

                        // The customer's PIN is what lets them claim the VAT.
                        // Its absence on an invoice is a real problem for them,
                        // so it is shown wherever it is known.
                        if (type == DocumentType.Invoice && !string.IsNullOrWhiteSpace(customer.KraPin))
                        {
                            c.Item().PaddingTop(3).Text($"PIN: {customer.KraPin}")
                                .FontSize(8.5f).Bold();
                        }
                    }
                });

                row.ConstantItem(14);

                row.RelativeItem().Column(c =>
                {
                    if (type == DocumentType.Quotation)
                    {
                        c.Item().Background("#FEF3C7").Padding(11).Column(x =>
                        {
                            x.Item().Text("This is a quotation, not a demand for payment.")
                                .FontSize(8.5f).Bold();
                            x.Item().PaddingTop(3)
                                .Text("Confirm acceptance to proceed. An invoice follows on acceptance.")
                                .FontSize(8).FontColor(Muted);
                        });
                    }
                    else if (type == DocumentType.Invoice && !string.IsNullOrWhiteSpace(order.QuotationNumber))
                    {
                        c.Item().Background(Wash).Padding(11).Column(x =>
                        {
                            x.Item().Text("Against quotation").FontSize(7.5f).Bold().FontColor(Muted);
                            x.Item().PaddingTop(3).Text(order.QuotationNumber).FontSize(10).Bold();
                        });
                    }
                    else if (type == DocumentType.DeliveryNote && !string.IsNullOrWhiteSpace(order.InvoiceNumber))
                    {
                        c.Item().Background(Wash).Padding(11).Column(x =>
                        {
                            x.Item().Text("Against invoice").FontSize(7.5f).Bold().FontColor(Muted);
                            x.Item().PaddingTop(3).Text(order.InvoiceNumber).FontSize(10).Bold();
                        });
                    }
                });
            });
        }

        private void ComposeLines(IContainer container, Order order, bool showPrices)
        {
            // The delivery note (showPrices == false) lists goods only. A
            // service is not delivered, and a signature under 'goods received'
            // against a penetration test would mean nothing.
            var lines = order.Lines
                .OrderBy(l => l.SortOrder)
                .Where(l => showPrices || !l.IsService)
                .ToList();

            container.Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(26);   // #
                    cols.RelativeColumn(showPrices ? 4 : 6);  // description
                    cols.ConstantColumn(42);   // qty

                    if (showPrices)
                    {
                        cols.ConstantColumn(70);  // unit price
                        cols.ConstantColumn(38);  // VAT %
                        cols.ConstantColumn(78);  // line total
                    }
                });

                table.Header(header =>
                {
                    header.Cell().Background(Primary).Padding(6)
                        .Text("#").FontSize(8).Bold().FontColor("#FFFFFF");
                    header.Cell().Background(Primary).Padding(6)
                        .Text("Description").FontSize(8).Bold().FontColor("#FFFFFF");
                    header.Cell().Background(Primary).Padding(6).AlignRight()
                        .Text("Qty").FontSize(8).Bold().FontColor("#FFFFFF");

                    if (showPrices)
                    {
                        header.Cell().Background(Primary).Padding(6).AlignRight()
                            .Text("Unit (excl.)").FontSize(8).Bold().FontColor("#FFFFFF");
                        header.Cell().Background(Primary).Padding(6).AlignRight()
                            .Text("VAT").FontSize(8).Bold().FontColor("#FFFFFF");
                        header.Cell().Background(Primary).Padding(6).AlignRight()
                            .Text("Total (excl.)").FontSize(8).Bold().FontColor("#FFFFFF");
                    }
                });

                var index = 1;

                foreach (var line in lines)
                {
                    var bg = index % 2 == 0 ? Wash : "#FFFFFF";

                    table.Cell().Background(bg).Padding(6)
                        .Text(index.ToString()).FontSize(8.5f).FontColor(Muted);

                    table.Cell().Background(bg).Padding(6).Column(c =>
                    {
                        var title = c.Item().Text(line.Description).FontSize(9);
                        if (line.IsService) title.Bold();

                        if (!string.IsNullOrWhiteSpace(line.Details))
                            c.Item().PaddingTop(2).Text(line.Details).FontSize(8).FontColor(Muted);

                        if (!string.IsNullOrWhiteSpace(line.Sku))
                            c.Item().Text(line.Sku).FontSize(7.5f).FontColor(Muted);
                    });

                    table.Cell().Background(bg).Padding(6).Column(c =>
                    {
                        c.Item().AlignRight().Text(line.Quantity.ToString()).FontSize(9);

                        if (line.IsService && !string.IsNullOrWhiteSpace(line.Unit))
                            c.Item().AlignRight().Text(line.Unit).FontSize(7.5f).FontColor(Muted);
                    });

                    if (showPrices)
                    {
                        table.Cell().Background(bg).Padding(6).AlignRight()
                            .Text(line.UnitPriceExVat.ToString("N2")).FontSize(9);

                        table.Cell().Background(bg).Padding(6).AlignRight()
                            .Text($"{line.VatRate:N0}%").FontSize(8.5f).FontColor(Muted);

                        table.Cell().Background(bg).Padding(6).AlignRight()
                            .Text(line.LineSubtotalExVat.ToString("N2")).FontSize(9).Bold();
                    }

                    index++;
                }
            });
        }

        private void ComposeTotals(IContainer container, Order order, DocumentType type)
        {
            container.Row(row =>
            {
                row.RelativeItem();

                row.ConstantItem(250).Column(col =>
                {
                    // Named TotalRow rather than Line, which collides with the
                    // colour constant of that name - and QuestPDF's Bold()
                    // takes no argument, so emphasis is applied conditionally
                    // rather than passed as a flag.
                    void TotalRow(string label, decimal value, bool bold = false, string? colour = null)
                    {
                        col.Item().PaddingVertical(3).Row(r =>
                        {
                            var labelText = r.RelativeItem().Text(label).FontSize(bold ? 10 : 9);
                            if (bold) labelText.Bold();
                            labelText.FontColor(colour ?? (bold ? Ink : Muted));

                            var valueText = r.ConstantItem(100).AlignRight()
                                .Text(value.ToString("N2")).FontSize(bold ? 11 : 9);
                            if (bold) valueText.Bold();
                            valueText.FontColor(colour ?? Ink);
                        });
                    }

                    TotalRow("Subtotal (excl. VAT)", order.SubtotalExVat);

                    if (order.DiscountAmount > 0)
                        TotalRow("Discount", -order.DiscountAmount);

                    // Make the delivery fee explicit on every quotation,
                    // including quotes where delivery is currently free.
                    if (order.DeliveryCharge > 0 || type == DocumentType.Quotation)
                        TotalRow(type == DocumentType.Quotation ? "Delivery fee" : "Delivery", order.DeliveryCharge);

                    TotalRow("VAT (16%)", order.VatAmount);

                    col.Item().PaddingVertical(5).LineHorizontal(1).LineColor(Line);

                    TotalRow("TOTAL (KSh)", order.TotalIncVat, bold: true, colour: Primary);

                    // Shown only where it means something. On a quotation
                    // nothing has been paid, and printing "Balance due" on a
                    // document that explicitly is not a demand for payment
                    // would contradict the notice beside it.
                    if ((type == DocumentType.Invoice || type == DocumentType.Receipt)
                        && order.AmountPaid > 0)
                    {
                        col.Item().PaddingTop(4);
                        TotalRow("Paid to date", order.AmountPaid, colour: "#15803D");
                        TotalRow("Balance due", order.BalanceDue, bold: true,
                            colour: order.BalanceDue > 0 ? "#DC2626" : "#15803D");
                    }
                });
            });
        }

        private void ComposePaymentBlock(IContainer container, Order order, OrderPayment payment)
        {
            container.Background("#DCFCE7").Padding(13).Column(col =>
            {
                col.Item().Text("PAYMENT RECEIVED WITH THANKS")
                    .FontSize(8).Bold().FontColor("#15803D").LetterSpacing(0.06f);

                col.Item().PaddingTop(6).Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text("Amount").FontSize(8).FontColor(Muted);
                        c.Item().Text($"KSh {payment.Amount:N2}").FontSize(15).Bold();
                    });

                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text("Method").FontSize(8).FontColor(Muted);
                        c.Item().Text(payment.Method).FontSize(10).Bold();
                    });

                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text("Reference").FontSize(8).FontColor(Muted);
                        c.Item().Text(payment.Reference ?? "-").FontSize(10).Bold();
                    });

                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text("Received").FontSize(8).FontColor(Muted);
                        c.Item().Text($"{payment.ReceivedAtUtc:dd MMM yyyy}").FontSize(10).Bold();
                    });
                });
            });
        }

        private void ComposeBankDetails(IContainer container)
        {
            container.Background(Wash).Padding(13).Column(col =>
            {
                col.Item().Text("HOW TO PAY").FontSize(8).Bold().FontColor(Muted).LetterSpacing(0.06f);

                col.Item().PaddingTop(6).Row(row =>
                {
                    if (!string.IsNullOrWhiteSpace(_seller.BankName))
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text("Bank transfer").FontSize(8.5f).Bold();
                            c.Item().Text(_seller.BankName).FontSize(8.5f).FontColor(Muted);

                            if (!string.IsNullOrWhiteSpace(_seller.BankAccountName))
                                c.Item().Text(_seller.BankAccountName).FontSize(8.5f).FontColor(Muted);

                            if (!string.IsNullOrWhiteSpace(_seller.BankAccountNumber))
                                c.Item().Text($"A/C {_seller.BankAccountNumber}").FontSize(8.5f).FontColor(Muted);

                            if (!string.IsNullOrWhiteSpace(_seller.BankBranch))
                                c.Item().Text(_seller.BankBranch).FontSize(8.5f).FontColor(Muted);
                        });
                    }

                    if (!string.IsNullOrWhiteSpace(_seller.MpesaPaybill))
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text("M-Pesa").FontSize(8.5f).Bold();
                            c.Item().Text($"Paybill {_seller.MpesaPaybill}").FontSize(8.5f).FontColor(Muted);

                            if (!string.IsNullOrWhiteSpace(_seller.MpesaAccount))
                                c.Item().Text($"Account {_seller.MpesaAccount}").FontSize(8.5f).FontColor(Muted);
                        });
                    }
                });
            });
        }

        private void ComposeSignatureBlock(IContainer container)
        {
            // A delivery note only does its job once someone signs it. Without
            // a signature there is no evidence the goods arrived, which is the
            // entire reason the document exists.
            container.Row(row =>
            {
                void Block(string label)
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().PaddingTop(26).LineHorizontal(1).LineColor(Ink);
                        c.Item().PaddingTop(4).Text(label).FontSize(8).FontColor(Muted);
                    });
                }

                Block("Delivered by (name & signature)");
                row.ConstantItem(26);
                Block("Received by (name & signature)");
                row.ConstantItem(26);

                row.ConstantItem(110).Column(c =>
                {
                    c.Item().PaddingTop(26).LineHorizontal(1).LineColor(Ink);
                    c.Item().PaddingTop(4).Text("Date").FontSize(8).FontColor(Muted);
                });
            });
        }

        private void ComposeFooter(IContainer container, DocumentType type)
        {
            container.Column(col =>
            {
                col.Item().LineHorizontal(0.8f).LineColor(Line);

                var terms = type switch
                {
                    DocumentType.Quotation => _seller.QuotationTerms,
                    DocumentType.Invoice => _seller.InvoiceTerms,
                    _ => null
                };

                if (!string.IsNullOrWhiteSpace(terms))
                {
                    col.Item().PaddingTop(6).Text(terms).FontSize(7.5f).FontColor(Muted);
                }

                col.Item().PaddingTop(6).Row(row =>
                {
                    row.RelativeItem().Text(_seller.Website ?? _seller.Name)
                        .FontSize(7.5f).FontColor(Muted);

                    row.RelativeItem().AlignRight().Text(t =>
                    {
                        t.DefaultTextStyle(s => s.FontSize(7.5f).FontColor(Muted));
                        t.Span("Page ");
                        t.CurrentPageNumber();
                        t.Span(" of ");
                        t.TotalPages();
                    });
                });
            });
        }

        // ==================== HELPERS ====================

        private static string TitleFor(DocumentType type) => type switch
        {
            DocumentType.Quotation => "QUOTATION",
            DocumentType.Invoice => "TAX INVOICE",
            DocumentType.DeliveryNote => "DELIVERY NOTE",
            DocumentType.Receipt => "PAYMENT RECEIPT",
            _ => "DOCUMENT"
        };

        private static string NumberFor(Order order, DocumentType type) => type switch
        {
            DocumentType.Quotation => order.QuotationNumber ?? "DRAFT",
            DocumentType.Invoice => order.InvoiceNumber ?? "DRAFT",
            DocumentType.DeliveryNote => order.DeliveryNoteNumber ?? "DRAFT",
            DocumentType.Receipt => order.ReceiptNumber ?? "DRAFT",
            _ => "-"
        };

        private static string DateLabelFor(Order order, DocumentType type) => type switch
        {
            DocumentType.Quotation => $"Issued {order.QuotedAtUtc ?? DateTime.UtcNow:dd MMM yyyy}",
            DocumentType.Invoice => $"Issued {order.InvoicedAtUtc ?? DateTime.UtcNow:dd MMM yyyy}",
            DocumentType.DeliveryNote => $"Dispatched {order.DeliveredAtUtc ?? DateTime.UtcNow:dd MMM yyyy}",
            DocumentType.Receipt => $"Issued {order.PaidAtUtc ?? DateTime.UtcNow:dd MMM yyyy}",
            _ => DateTime.UtcNow.ToString("dd MMM yyyy")
        };

        private readonly SellerSettings _seller;
        private readonly string _contentRoot;

        public ShopDocumentGenerator(IOptions<SellerSettings> seller)
        {
            _seller = seller.Value;

            // AppContext.BaseDirectory rather than IHostEnvironment: this is a
            // class library shared by two applications, and taking a dependency
            // on the hosting abstractions just to resolve one file path is not
            // a trade worth making. BaseDirectory points at the running
            // application's output folder, which is what a relative path
            // resolves against.
            _contentRoot = AppContext.BaseDirectory;
        }

        /// <summary>
        /// Resolves the configured logo path, accepting either an absolute
        /// path or one relative to the application root.
        ///
        /// Relative is preferable: an absolute Windows path in configuration
        /// works on a development machine and silently produces logo-less
        /// documents on a Linux server, where the file simply is not at
        /// D:\Cyber\... - and nothing errors, because a missing logo is
        /// handled gracefully. A document quietly losing its letterhead in
        /// production is exactly the kind of failure nobody notices until a
        /// client mentions it.
        /// </summary>
        private string? ResolveLogoPath()
        {
            if (string.IsNullOrWhiteSpace(_seller.LogoPath)) return null;

            var path = Path.IsPathRooted(_seller.LogoPath)
                ? _seller.LogoPath
                : Path.Combine(_contentRoot, _seller.LogoPath);

            return File.Exists(path) ? path : null;
        }
    }
}

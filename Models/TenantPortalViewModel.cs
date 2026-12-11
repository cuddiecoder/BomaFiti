namespace BomaFiti.Models;

public sealed class TenantPortalViewModel
{
    public string TenantName { get; init; } = string.Empty;
    public string? PropertyName { get; init; }
    public string? UnitNumber { get; init; }
    public decimal CurrentBalance { get; init; }
    public IReadOnlyList<TenantInvoiceRow> Invoices { get; init; } = [];
    public IReadOnlyList<TenantPaymentRow> Payments { get; init; } = [];
}

public sealed record TenantInvoiceRow(
    string InvoiceNumber,
    DateTime DueDate,
    decimal TotalAmount,
    decimal AmountPaid,
    string Status);

public sealed record TenantPaymentRow(
    string ReceiptNumber,
    DateTime ReceivedDate,
    decimal Amount,
    string Method);

using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models;

public sealed class BankStatementMappingViewModel
{
    public string CsvBase64 { get; set; } = string.Empty;
    public List<string> Headers { get; set; } = new();
    [Range(0, 100)] public int DateColumn { get; set; }
    [Range(0, 100)] public int AmountColumn { get; set; }
    [Range(0, 100)] public int ReferenceColumn { get; set; }
    public int? AccountReferenceColumn { get; set; }
    public int? PayerColumn { get; set; }
}

public sealed class BankStatementPreviewViewModel
{
    public List<BankStatementLeaseOption> Leases { get; set; } = new();
    public List<BankStatementRowViewModel> Rows { get; set; } = new();
}

public sealed class BankStatementRowViewModel
{
    public int RowNumber { get; set; }
    public int? LeaseId { get; set; }
    public string TransactionDate { get; set; } = string.Empty;
    public string AmountText { get; set; } = string.Empty;
    public string Reference { get; set; } = string.Empty;
    public string? AccountReference { get; set; }
    public string? Payer { get; set; }
    public string? Issue { get; set; }
}

public sealed record BankStatementLeaseOption(int Id, string Label, string AccountReference);
public sealed class BankStatementImportResultViewModel
{
    public List<BankStatementImportResultRow> Rows { get; set; } = new();
}
public sealed record BankStatementImportResultRow(int RowNumber, string Reference, bool Success, string Message);

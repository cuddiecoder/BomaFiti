using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Boma;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using Trustline.Boma.Data;
using Trustline.Boma.Models;
using Trustline.Boma.Services;

namespace BomaFiti.Areas.Boma.Controllers;

[Area("Boma")]
[Authorize(Policy = "ModuleAccess:boma")]
[Authorize(Policy = "AreaAccess:boma:payments")]
public sealed class BankReconciliationController(BomaDbContext db, ICurrentCompanyContext company, IPaymentService payments) : Controller
{
    [HttpGet]
    public IActionResult Import() => View(new BankStatementMappingViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(3 * 1024 * 1024)]
    public async Task<IActionResult> Upload(IFormFile? file, CancellationToken ct)
    {
        if (file == null || file.Length == 0 || file.Length > 2 * 1024 * 1024)
        {
            ModelState.AddModelError(string.Empty, "Choose a CSV statement no larger than 2 MB.");
            return View("Import", new BankStatementMappingViewModel());
        }
        if (!Path.GetExtension(file.FileName).Equals(".csv", StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError(string.Empty, "Upload a CSV export from your bank.");
            return View("Import", new BankStatementMappingViewModel());
        }
        string csv;
        using (var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            csv = await reader.ReadToEndAsync(ct);
        try
        {
            var rows = BankStatementCsvReader.Read(csv);
            if (rows.Count < 2 || rows[0].Length < 2) throw new InvalidDataException("The CSV needs a header row and at least one transaction row.");
            var headers = rows[0].Select((value, index) => string.IsNullOrWhiteSpace(value) ? $"Column {index + 1}" : value.Trim()).ToList();
            var vm = new BankStatementMappingViewModel { CsvBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(csv)), Headers = headers };
            vm.DateColumn = Find(headers, "date", "transaction date", "value date");
            vm.AmountColumn = Find(headers, "credit", "paid in", "deposit", "amount");
            vm.ReferenceColumn = Find(headers, "reference", "transaction id", "transaction code", "receipt", "ref");
            vm.AccountReferenceColumn = FindOptional(headers, "account", "account number", "narration", "description");
            vm.PayerColumn = FindOptional(headers, "payer", "sender", "customer", "name");
            return View("Map", vm);
        }
        catch (InvalidDataException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View("Import", new BankStatementMappingViewModel());
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Preview(BankStatementMappingViewModel mapping, CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        var csv = Decode(mapping.CsvBase64);
        if (csv == null) return BadRequest("The statement preview expired. Upload the CSV again.");
        IReadOnlyList<string[]> rows;
        try { rows = BankStatementCsvReader.Read(csv); }
        catch (InvalidDataException ex) { return BadRequest(ex.Message); }
        var headers = rows.FirstOrDefault();
        if (headers == null || !ValidColumn(mapping.DateColumn, headers.Length) || !ValidColumn(mapping.AmountColumn, headers.Length)
            || !ValidColumn(mapping.ReferenceColumn, headers.Length) || !ValidOptionalColumn(mapping.AccountReferenceColumn, headers.Length)
            || !ValidOptionalColumn(mapping.PayerColumn, headers.Length)) return BadRequest("Choose valid columns for the transaction fields.");

        var leases = await db.Leases.AsNoTracking().Include(l => l.Tenant).Include(l => l.Unit).ThenInclude(u => u.Property)
            .Where(l => l.IsActive && l.Unit.Property.CompanyId == companyId)
            .OrderBy(l => l.Unit.Property.Name).ThenBy(l => l.Unit.UnitNumber)
            .Select(l => new BankStatementLeaseOption(l.Id,
                $"{l.Tenant.Name} — {l.Unit.Property.Name}, {l.Unit.UnitNumber}", l.Unit.AccountReference ?? l.Unit.UnitNumber))
            .ToListAsync(ct);
        var byReference = leases.GroupBy(x => UnitReferences.Normalize(x.AccountReference), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0 && g.Count() == 1).ToDictionary(g => g.Key, g => g.Single().Id, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var preview = new BankStatementPreviewViewModel { Leases = leases };
        for (var index = 1; index < rows.Count; index++)
        {
            var row = rows[index];
            string Cell(int? col) => col.HasValue && col.Value < row.Length ? row[col.Value].Trim() : string.Empty;
            var refValue = Cell(mapping.ReferenceColumn);
            var account = Cell(mapping.AccountReferenceColumn);
            var dateText = Cell(mapping.DateColumn);
            var amountText = Cell(mapping.AmountColumn);
            var payer = Cell(mapping.PayerColumn);
            var item = new BankStatementRowViewModel { RowNumber = index + 1, Reference = refValue, AccountReference = account, TransactionDate = dateText, AmountText = amountText, Payer = payer };
            if (!DateTime.TryParse(dateText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var received)) item.Issue = "Invalid transaction date.";
            else item.TransactionDate = received.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!TryAmount(amountText, out var amount) || amount <= 0 || amount > 50_000_000m) item.Issue ??= "Amount must be greater than zero and no more than KSh 50,000,000.";
            else item.AmountText = amount.ToString("0.00", CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(refValue) || refValue.Length > 60) item.Issue ??= "A transaction reference of up to 60 characters is required.";
            else if (!seen.Add(refValue)) item.Issue ??= "Duplicate transaction reference in this file.";
            if (DateTime.TryParse(item.TransactionDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var validDate)
                && validDate.Date > DateTime.UtcNow.Date) item.Issue ??= "Transaction date is in the future.";
            if (account.Length > 60) item.Issue ??= "Account reference is longer than 60 characters.";
            if (!string.IsNullOrWhiteSpace(account) && byReference.TryGetValue(UnitReferences.Normalize(account), out var match)) item.LeaseId = match;
            preview.Rows.Add(item);
        }
        if (preview.Rows.Count == 0) return BadRequest("No transaction rows were found.");
        return View(preview);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(8 * 1024 * 1024)]
    public async Task<IActionResult> Post(BankStatementPreviewViewModel model, CancellationToken ct)
    {
        var companyId = await company.GetEffectiveCompanyIdAsync();
        if (companyId == null) return Forbid();
        if (model.Rows == null || model.Rows.Count is 0 or > 2000) return BadRequest("The import must contain between 1 and 2,000 rows.");
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var results = new BankStatementImportResultViewModel();
        var seenReferences = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in model.Rows)
        {
            // Revalidate all client-posted preview fields. The preview is editable HTML and
            // hidden fields can be changed, so its Issue flag is informational only.
            if (!row.LeaseId.HasValue || !DateTime.TryParseExact(row.TransactionDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !TryAmount(row.AmountText, out var amount) || amount <= 0 || amount > 50_000_000m
                || date.Date > DateTime.UtcNow.Date || string.IsNullOrWhiteSpace(row.Reference) || row.Reference.Length > 60
                || string.IsNullOrWhiteSpace(row.Reference) || !seenReferences.Add(row.Reference.Trim())
                || (row.AccountReference?.Length ?? 0) > 60 || (row.Payer?.Length ?? 0) > 120)
            {
                results.Rows.Add(new(row.RowNumber, row.Reference, false, "This row has invalid or duplicate values. Review the date, amount, reference, payer, and tenant."));
                continue;
            }
            try
            {
                var result = await payments.RecordAsync(new RecordPaymentRequest
                {
                    CompanyId = companyId.Value, LeaseId = row.LeaseId.Value, Amount = amount,
                    Method = PaymentMethod.Bank, ReceivedDate = date, ExternalReference = row.Reference,
                    AccountReference = row.AccountReference, PayerName = row.Payer, Notes = "Bank statement CSV reconciliation.",
                    AllocationType = PaymentAllocationType.Combined, UserId = userId
                }, ct);
                results.Rows.Add(new(row.RowNumber, row.Reference, result.Success, result.Success ? $"Posted {result.ReceiptNumber}. {result.Message}" : result.Message));
            }
            catch (Exception)
            {
                results.Rows.Add(new(row.RowNumber, row.Reference, false, "Could not post this transaction. Check the reference and try again."));
            }
        }
        return View("Results", results);
    }

    private static bool ValidColumn(int col, int length) => col >= 0 && col < length;
    private static bool ValidOptionalColumn(int? col, int length) => !col.HasValue || ValidColumn(col.Value, length);
    private static string? Decode(string value)
    {
        try { return string.IsNullOrWhiteSpace(value) || value.Length > 3_000_000 ? null : Encoding.UTF8.GetString(Convert.FromBase64String(value)); }
        catch (FormatException) { return null; }
    }
    private static bool TryAmount(string value, out decimal amount) => decimal.TryParse(value,
        NumberStyles.Number | NumberStyles.AllowCurrencySymbol, CultureInfo.InvariantCulture, out amount);
    private static int Find(IReadOnlyList<string> headers, params string[] matches) =>
        Math.Max(0, FindOptional(headers, matches) ?? 0);
    private static int? FindOptional(IReadOnlyList<string> headers, params string[] matches) =>
        headers.Select((text, index) => new { text, index }).FirstOrDefault(x => matches.Any(m => x.text.Contains(m, StringComparison.OrdinalIgnoreCase)))?.index;
}

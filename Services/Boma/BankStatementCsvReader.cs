using System.Text;

namespace BomaFiti.Services.Boma;

/// <summary>Small RFC-4180 style CSV reader used for bank statement imports.</summary>
public static class BankStatementCsvReader
{
    public static IReadOnlyList<string[]> Read(string content, int maxRows = 2000)
    {
        if (string.IsNullOrWhiteSpace(content)) return Array.Empty<string[]>();
        content = content.TrimStart('\uFEFF');
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < content.Length; i++)
        {
            var ch = content[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < content.Length && content[i + 1] == '"') { field.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else field.Append(ch);
                continue;
            }
            if (ch == '"' && field.Length == 0) { quoted = true; continue; }
            if (ch == ',') { row.Add(field.ToString()); field.Clear(); continue; }
            if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < content.Length && content[i + 1] == '\n') i++;
                row.Add(field.ToString()); field.Clear();
                if (row.Any(x => !string.IsNullOrWhiteSpace(x))) rows.Add(row.ToArray());
                row.Clear();
                if (rows.Count > maxRows + 1) throw new InvalidDataException($"The statement has more than {maxRows} rows.");
                continue;
            }
            field.Append(ch);
        }
        if (quoted) throw new InvalidDataException("The CSV has an unterminated quoted field.");
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); if (row.Any(x => !string.IsNullOrWhiteSpace(x))) rows.Add(row.ToArray()); }
        if (rows.Count > maxRows + 1) throw new InvalidDataException($"The statement has more than {maxRows} rows.");
        return rows;
    }
}

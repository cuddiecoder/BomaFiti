using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace BomaFiti.Services.Boma;

/// <summary>Builds UTF-8 CSV files that open cleanly in Excel.</summary>
public static class BomaExcelCsv
{
    public static byte[] Create(IEnumerable<string> headers, IEnumerable<IEnumerable<object?>> rows)
    {
        var csv = new StringBuilder();
        AppendRow(csv, headers.Cast<object?>());
        foreach (var row in rows) AppendRow(csv, row);
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
    }

    private static void AppendRow(StringBuilder csv, IEnumerable<object?> values)
    {
        var first = true;
        foreach (var value in values)
        {
            if (!first) csv.Append(',');
            first = false;
            csv.Append(Escape(value));
        }
        csv.Append("\r\n");
    }

    private static string Escape(object? value)
    {
        if (value == null) return "\"\"";
        var text = value switch
        {
            DateTime date => date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            decimal number => number.ToString("0.00", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
            _ => value.ToString() ?? string.Empty
        };

        if (value is string)
        {
            var probe = text.TrimStart(' ', '\t', '\r', '\n');
            if (probe.Length > 0 && "=+-@".Contains(probe[0])) text = "'" + text;
        }
        return "\"" + text.Replace("\r", " ").Replace("\n", " ").Replace("\"", "\"\"") + "\"";
    }
}

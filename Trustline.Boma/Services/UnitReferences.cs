using System;
using System.Linq;

namespace Trustline.Boma.Models
{
    /// <summary>
    /// A unit's number is the account number its tenant types when paying by
    /// M-Pesa Paybill or bank transfer. People type it loosely ("c6", "C 6", "C-6"),
    /// so matching ignores case, spaces, dashes and punctuation: all of those read
    /// as C6. The stored value on a unit (Unit.AccountReference) is this form.
    /// </summary>
    public static class UnitReferences
    {
        /// <summary>Capital letters and digits only. "Ground Floor 3" becomes "GROUNDFLOOR3".</summary>
        public static string Normalize(string? raw) =>
            new string((raw ?? string.Empty)
                .Where(char.IsAsciiLetterOrDigit)
                .Select(char.ToUpperInvariant)
                .ToArray());
    }
}

using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace BomaFiti.Services.Sms
{
    /// <summary>
    /// One personalised message, ready to send.
    /// </summary>
    public record CustomMessage(string Mobile, string Message, int RowNumber);

    /// <summary>
    /// The result of expanding a template across every row of an upload.
    /// </summary>
    public record CustomMessageBuildResult(
        IReadOnlyList<CustomMessage> Messages,
        IReadOnlyList<string> Errors,
        int TotalSegments);

    /// <summary>
    /// Substitutes spreadsheet values into a message template.
    ///
    /// PLACEHOLDER SYNTAX: __ColumnName__ - matching the convention already
    /// familiar from Advanta's own interface, so clients moving across do not
    /// have to learn a different one. Double underscores are unlikely to
    /// appear in ordinary message text, which keeps false substitutions rare.
    ///
    /// WHY SUBSTITUTION HAPPENS SERVER-SIDE AT SEND TIME rather than the
    /// browser building the messages: the browser has the preview row only,
    /// and building 2,000 messages client-side then posting them would let a
    /// tampered request send arbitrary text to arbitrary numbers while the
    /// cost estimate showed something else entirely.
    /// </summary>
    public static class CustomMessageBuilder
    {
        /// <summary>
        /// Converts a column header into its placeholder token.
        /// "Order Number" becomes "__Order Number__".
        /// </summary>
        public static string ToPlaceholder(string header) => $"__{header}__";

        /// <summary>
        /// Substitutes one row's values into the template.
        ///
        /// Missing columns are replaced with an empty string rather than left
        /// as a visible "__Name__" in the delivered message - a blank gap
        /// reads as a minor formatting slip, whereas raw placeholder syntax
        /// reaching a customer looks broken.
        /// </summary>
        public static string Substitute(string template, IReadOnlyList<string> headers, IReadOnlyList<string> row)
        {
            var result = new StringBuilder(template);

            for (var i = 0; i < headers.Count; i++)
            {
                var value = i < row.Count ? row[i] : string.Empty;
                result.Replace(ToPlaceholder(headers[i]), value ?? string.Empty);
            }

            // Any placeholder still present refers to a column that does not
            // exist - a typo in the template. Cleared rather than left
            // visible, for the reason above.
            return Regex.Replace(result.ToString(), @"__[^_]+__", string.Empty);
        }

        /// <summary>
        /// Builds every message for an upload, validating numbers as it goes.
        ///
        /// Note that segments are SUMMED across rows rather than multiplied by
        /// a per-recipient figure. With personalised messages each row can be
        /// a different length, so one recipient may cost 1 segment and another
        /// 3 - multiplying an average would misbill both.
        /// </summary>
        public static CustomMessageBuildResult Build(
            string template,
            IReadOnlyList<string> headers,
            IReadOnlyList<IReadOnlyList<string>> rows,
            string mobileColumn)
        {
            var messages = new List<CustomMessage>();
            var errors = new List<string>();
            var totalSegments = 0;

            var mobileIndex = headers
                .Select((h, i) => new { h, i })
                .FirstOrDefault(x => string.Equals(x.h, mobileColumn, StringComparison.OrdinalIgnoreCase))?.i ?? -1;

            if (mobileIndex < 0)
            {
                errors.Add($"Column '{mobileColumn}' was not found in the uploaded file.");
                return new CustomMessageBuildResult(messages, errors, 0);
            }

            // Tracks numbers already seen so a spreadsheet containing the same
            // person twice does not send - and bill - twice.
            var seen = new HashSet<string>();

            for (var r = 0; r < rows.Count; r++)
            {
                var row = rows[r];
                var rowNumber = r + 2; // +2: row 1 is the header, and users count from 1

                var rawMobile = mobileIndex < row.Count ? row[mobileIndex] : string.Empty;
                var normalized = PhoneNumberNormalizer.Normalize(rawMobile);

                if (!normalized.IsValid)
                {
                    errors.Add($"Row {rowNumber}: {normalized.Error}");
                    continue;
                }

                if (!seen.Add(normalized.Normalized!))
                {
                    errors.Add($"Row {rowNumber}: duplicate of an earlier row, skipped.");
                    continue;
                }

                var message = Substitute(template, headers, row);

                if (string.IsNullOrWhiteSpace(message))
                {
                    errors.Add($"Row {rowNumber}: the message came out empty after substitution.");
                    continue;
                }

                totalSegments += SmsSegmentCalculator.Calculate(message).SegmentCount;
                messages.Add(new CustomMessage(normalized.Normalized!, message, rowNumber));
            }

            return new CustomMessageBuildResult(messages, errors, totalSegments);
        }
    }
}
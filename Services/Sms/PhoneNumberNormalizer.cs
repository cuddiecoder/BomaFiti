using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BomaFiti.Services.Sms
{
    /// <summary>
    /// The outcome of trying to normalise a single phone number. Deliberately
    /// carries a reason on failure rather than just returning null, so the UI
    /// can tell a user WHICH of their 500 pasted numbers was rejected and why
    /// - "3 numbers invalid" with no detail is useless when importing a list.
    /// </summary>
    public record PhoneNormalizationResult(
        bool IsValid,
        string? Normalized,
        string Original,
        string? Error)
    {
        public static PhoneNormalizationResult Ok(string normalized, string original) =>
            new(true, normalized, original, null);

        public static PhoneNormalizationResult Fail(string original, string error) =>
            new(false, null, original, error);
    }

    /// <summary>
    /// Normalises Kenyan mobile numbers into the single canonical format
    /// Advanta expects: 254XXXXXXXXX (12 digits, no plus sign).
    ///
    /// WHY THIS EXISTS:
    /// Users paste numbers from spreadsheets, CRM exports, and WhatsApp in
    /// wildly inconsistent formats - 0712345678, +254712345678, 254712345678,
    /// 254 712 345 678, (0712) 345-678. All are the same subscriber. Without
    /// normalisation you get duplicate sends to the same person (billed twice)
    /// and silent delivery failures on the formats the gateway rejects.
    ///
    /// KENYAN MOBILE NUMBERING (Communications Authority of Kenya):
    /// - Country code: 254
    /// - Mobile subscriber numbers are 9 digits after the country code,
    ///   beginning with 7 (Safaricom, Airtel, older Telkom) or 1 (newer
    ///   allocations, primarily Safaricom 011x).
    /// - In local format the same number is written with a leading 0,
    ///   giving 10 digits: 07XXXXXXXX or 01XXXXXXXX.
    ///
    /// DELIBERATELY NOT SUPPORTED:
    /// Non-Kenyan numbers are rejected rather than passed through. Sending
    /// internationally has different rates and regulatory implications; silently
    /// accepting a foreign number here would produce surprise costs. If
    /// international sending is added later it should be an explicit feature,
    /// not an accident of loose validation.
    /// </summary>
    public static class PhoneNumberNormalizer
    {
        private const string KenyaCountryCode = "254";

        /// <summary>
        /// Valid Kenyan mobile prefixes in SUBSCRIBER form (i.e. after the
        /// country code, without the local leading zero). Kept as an explicit
        /// whitelist rather than "any 9 digits" so that landlines, shortcodes
        /// and typos are caught before they reach the gateway and fail.
        /// </summary>
        private static readonly string[] ValidSubscriberPrefixes = { "7", "1" };

        /// <summary>
        /// Strips everything that is not a digit. Handles spaces, hyphens,
        /// brackets, plus signs, and non-breaking spaces that commonly
        /// survive a copy-paste out of Excel.
        /// </summary>
        private static readonly Regex NonDigits = new(@"[^\d]", RegexOptions.Compiled);

        /// <summary>
        /// Normalises one number to 254XXXXXXXXX form.
        /// </summary>
        public static PhoneNormalizationResult Normalize(string? raw)
        {
            var original = raw ?? string.Empty;

            if (string.IsNullOrWhiteSpace(raw))
            {
                return PhoneNormalizationResult.Fail(original, "Number is empty.");
            }

            // Excel corruption check, done on the RAW value BEFORE non-digits
            // are stripped.
            //
            // Excel treats a long number like 254712345678 as numeric, shows
            // it as 2.54712E+11, and writes that back when saving as CSV. By
            // the time the "E" and "+" have been stripped it just looks like
            // a short number, and the resulting "wrong length" error sends
            // people hunting for a typo that is not there. Catching it here
            // lets the message name the real cause and the real fix.
            if (raw.Contains("E+", StringComparison.OrdinalIgnoreCase))
            {
                return PhoneNormalizationResult.Fail(original,
                    "Excel has converted this number to scientific notation. " +
                    "Format the Mobile column as Text in Excel, re-enter the number, and save again.");
            }

            var digits = NonDigits.Replace(raw, string.Empty);

            if (digits.Length == 0)
            {
                return PhoneNormalizationResult.Fail(original, "No digits found.");
            }

            // Reduce every accepted variant down to the 9-digit subscriber
            // number, then rebuild canonically. Doing it this way means each
            // input format is handled exactly once, in one place.
            string subscriber;

            if (digits.StartsWith(KenyaCountryCode) && digits.Length == 12)
            {
                // 254712345678
                subscriber = digits.Substring(3);
            }
            else if (digits.StartsWith("0") && digits.Length == 10)
            {
                // 0712345678 - local format
                subscriber = digits.Substring(1);
            }
            else if (digits.Length == 9)
            {
                // 712345678 - already bare subscriber form
                subscriber = digits;
            }
            else if (digits.StartsWith(KenyaCountryCode))
            {
                // Right country code but wrong overall length - caught
                // explicitly so the error message is useful.
                return PhoneNormalizationResult.Fail(original,
                    $"Expected 12 digits for a 254 number, found {digits.Length}.");
            }
            else
            {
                return PhoneNormalizationResult.Fail(original,
                    "Not a recognised Kenyan mobile number format.");
            }

            if (subscriber.Length != 9)
            {
                return PhoneNormalizationResult.Fail(original,
                    $"Subscriber number must be 9 digits, found {subscriber.Length}.");
            }

            if (!ValidSubscriberPrefixes.Any(p => subscriber.StartsWith(p)))
            {
                return PhoneNormalizationResult.Fail(original,
                    "Not a Kenyan mobile number (must start 07/01 or 254 7/1).");
            }

            return PhoneNormalizationResult.Ok(KenyaCountryCode + subscriber, original);
        }

        /// <summary>
        /// Normalises a batch, separating the valid from the invalid and
        /// REMOVING DUPLICATES among the valid ones.
        ///
        /// Deduplication matters financially: if a pasted list contains the
        /// same subscriber as both 0712345678 and +254712345678, sending to
        /// both bills the company twice for one recipient who receives the
        /// message twice. Normalising first, then deduplicating, catches
        /// that - deduplicating the raw strings would not.
        /// </summary>
        public static (List<string> Valid, List<PhoneNormalizationResult> Invalid) NormalizeBatch(
            IEnumerable<string?> rawNumbers)
        {
            var valid = new List<string>();
            var seen = new HashSet<string>();
            var invalid = new List<PhoneNormalizationResult>();

            foreach (var raw in rawNumbers)
            {
                var result = Normalize(raw);

                if (!result.IsValid)
                {
                    invalid.Add(result);
                    continue;
                }

                // Only the first occurrence is kept; later duplicates are
                // silently dropped rather than reported as errors, since a
                // duplicate is not a user mistake worth surfacing.
                if (seen.Add(result.Normalized!))
                {
                    valid.Add(result.Normalized!);
                }
            }

            return (valid, invalid);
        }

        /// <summary>
        /// Splits a free-text blob of numbers (comma, semicolon, newline,
        /// space or tab separated) into individual entries, then normalises
        /// them. This is what a "paste your recipients here" textarea needs.
        /// </summary>
        public static (List<string> Valid, List<PhoneNormalizationResult> Invalid) ParseAndNormalize(
            string? blob)
        {
            if (string.IsNullOrWhiteSpace(blob))
            {
                return (new List<string>(), new List<PhoneNormalizationResult>());
            }

            var parts = blob.Split(
                new[] { ',', ';', '\n', '\r', '\t', ' ' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            return NormalizeBatch(parts);
        }

        /// <summary>
        /// Formats a canonical 254XXXXXXXXX number back into readable local
        /// form (0712 345 678) for display. Never use the output of this for
        /// sending - it exists purely so the UI does not show raw 254 strings.
        /// </summary>
        public static string ToDisplayFormat(string? normalized)
        {
            if (string.IsNullOrWhiteSpace(normalized) || normalized.Length != 12)
            {
                return normalized ?? string.Empty;
            }

            var subscriber = normalized.Substring(3);
            return $"0{subscriber.Substring(0, 3)} {subscriber.Substring(3, 3)} {subscriber.Substring(6, 3)}";
        }
    }
}
using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BomaFiti.Services.Shop
{
    /// <summary>
    /// Turns a product or category name into a URL-safe slug.
    ///
    /// WHY SLUGS ARE STORED rather than generated at render time: a slug
    /// appears in every link to a product. Deriving it from the name on each
    /// request would mean that renaming a product silently invalidates every
    /// link anyone has shared or search engines have indexed. Storing it means
    /// a rename is a deliberate, visible decision.
    /// </summary>
    public static class SlugGenerator
    {
        private static readonly Regex NonSlugChars = new(@"[^a-z0-9\s-]", RegexOptions.Compiled);
        private static readonly Regex Whitespace = new(@"[\s-]+", RegexOptions.Compiled);

        public static string Generate(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;

            // Accented characters are folded to their base form so that
            // "Câble" and "Cable" do not produce two different slugs for what
            // a customer would read as the same word.
            var normalized = input.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();

            foreach (var ch in normalized)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(ch);
                }
            }

            var slug = sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();

            slug = NonSlugChars.Replace(slug, string.Empty);
            slug = Whitespace.Replace(slug, "-").Trim('-');

            // Capped so a long product name cannot produce an unwieldy URL.
            return slug.Length > 150 ? slug.Substring(0, 150).TrimEnd('-') : slug;
        }

        /// <summary>
        /// Generates a slug that does not collide with one already taken.
        ///
        /// Appends -2, -3 and so on rather than failing, because two products
        /// legitimately called "Wireless Router" is an ordinary situation and
        /// rejecting the second would be an odd thing to make someone resolve
        /// by hand.
        /// </summary>
        public static string GenerateUnique(string input, Func<string, bool> isTaken)
        {
            var baseSlug = Generate(input);

            if (string.IsNullOrEmpty(baseSlug)) baseSlug = "item";

            if (!isTaken(baseSlug)) return baseSlug;

            for (var i = 2; i < 1000; i++)
            {
                var candidate = $"{baseSlug}-{i}";
                if (!isTaken(candidate)) return candidate;
            }

            // A thousand products with the same name is implausible enough
            // that a timestamp is a reasonable last resort rather than an
            // error the user has to understand.
            return $"{baseSlug}-{DateTime.UtcNow:yyyyMMddHHmmss}";
        }
    }
}
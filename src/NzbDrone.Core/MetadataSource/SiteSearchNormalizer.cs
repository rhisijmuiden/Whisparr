using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Common.Extensions;

namespace NzbDrone.Core.MetadataSource
{
    /// <summary>
    /// Helpers that make site (studio) lookups more forgiving. Users type site names in many shapes:
    /// "BlackedRaw", "blacked raw", "blacked-raw", "www.blackedraw.com", "Blacked Raw (2015)".
    /// The metadata API only matches some of those, so we generate a few sensible variants and
    /// compare results on a "compact" form (lowercase letters and digits only).
    /// </summary>
    public static class SiteSearchNormalizer
    {
        private const int MaxVariants = 4;

        private static readonly Regex UrlPrefixRegex = new Regex(@"^(?:https?://)?(?:www\.)?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex UrlPathRegex = new Regex(@"/.*$", RegexOptions.Compiled);
        private static readonly Regex TldRegex = new Regex(@"\.(?:com|net|org|xxx|tv|eu|co\.uk|nl|de|fr|es|it|cz|ru|jp|io|club|porn|sex|adult)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex YearSuffixRegex = new Regex(@"\s*\(?\b(?:19|20)\d{2}\b\)?\s*$", RegexOptions.Compiled);
        private static readonly Regex SeparatorRegex = new Regex(@"[\-_.:+/\\|,;!?'""`´’‘()\[\]{}]+", RegexOptions.Compiled);
        private static readonly Regex MultiSpaceRegex = new Regex(@"\s{2,}", RegexOptions.Compiled);
        private static readonly Regex CamelCaseRegex = new Regex(@"(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=\d)|(?<=\d)(?=[A-Za-z])", RegexOptions.Compiled);
        private static readonly Regex NonAlphaNumericRegex = new Regex(@"[^a-z0-9]+", RegexOptions.Compiled);

        /// <summary>
        /// Lowercase, without diacritics, with '&amp;' spelled out and everything that is not a letter or digit removed.
        /// "Blacked Raw" and "BLACKED.raw" both become "blackedraw".
        /// </summary>
        public static string Compact(string value)
        {
            if (value.IsNullOrWhiteSpace())
            {
                return string.Empty;
            }

            var result = value.RemoveDiacritics().ToLowerInvariant().Replace("&", "and");

            return NonAlphaNumericRegex.Replace(result, string.Empty);
        }

        /// <summary>
        /// Strips url noise (scheme, www, tld, path), separators and a trailing year, leaving words separated by single spaces.
        /// </summary>
        public static string Clean(string value)
        {
            if (value.IsNullOrWhiteSpace())
            {
                return string.Empty;
            }

            var result = value.Trim();

            if (result.Contains('.') && !result.Contains(' '))
            {
                result = UrlPrefixRegex.Replace(result, string.Empty);
                result = UrlPathRegex.Replace(result, string.Empty);
                result = TldRegex.Replace(result, string.Empty);
            }

            result = SeparatorRegex.Replace(result, " ");
            result = MultiSpaceRegex.Replace(result, " ").Trim();

            var withoutYear = YearSuffixRegex.Replace(result, string.Empty).Trim();

            return withoutYear.IsNullOrWhiteSpace() ? result : withoutYear;
        }

        /// <summary>
        /// Ordered list of search terms to try against the metadata API, the user's own input first.
        /// </summary>
        public static List<string> GetQueryVariants(string term)
        {
            var variants = new List<string>();

            if (term.IsNullOrWhiteSpace())
            {
                return variants;
            }

            var original = term.Trim();
            var cleaned = Clean(original);

            variants.Add(original);
            variants.Add(cleaned);

            // "BlackedRaw" -> "Blacked Raw", "21Sextury" -> "21 Sextury"
            var splitCamel = MultiSpaceRegex.Replace(CamelCaseRegex.Replace(cleaned, " "), " ").Trim();
            variants.Add(splitCamel);

            // "blacked raw" -> "blackedraw"
            variants.Add(cleaned.Replace(" ", string.Empty));

            // "brazzers exxtra" -> "brazzers": helps when only the network or the first word is known to the API
            var words = cleaned.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 1 && words[0].Length >= 4)
            {
                variants.Add(words[0]);
            }

            return variants
                .Where(v => v.IsNotNullOrWhiteSpace() && v.Length >= 2)
                .Select(v => v.ToLowerInvariant())
                .Distinct()
                .Take(MaxVariants)
                .ToList();
        }
    }
}

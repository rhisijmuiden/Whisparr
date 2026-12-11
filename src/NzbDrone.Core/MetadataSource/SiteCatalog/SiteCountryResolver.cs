using System;
using System.Collections.Generic;
using NzbDrone.Common.Extensions;

namespace NzbDrone.Core.MetadataSource.SiteCatalog
{
    /// <summary>
    /// ThePornDB does not store a country per site, so we use (in order) the country the metadata
    /// server sends, the country code of the site's domain and the language of its scenes.
    /// </summary>
    public static class SiteCountryResolver
    {
        private static readonly Dictionary<string, string> DomainCountries = new(StringComparer.OrdinalIgnoreCase)
        {
            { "uk", "GB" }, { "gb", "GB" }, { "de", "DE" }, { "nl", "NL" }, { "be", "BE" }, { "fr", "FR" },
            { "es", "ES" }, { "it", "IT" }, { "pt", "PT" }, { "br", "BR" }, { "cz", "CZ" }, { "sk", "SK" },
            { "hu", "HU" }, { "pl", "PL" }, { "ru", "RU" }, { "ua", "UA" }, { "ro", "RO" }, { "at", "AT" },
            { "ch", "CH" }, { "dk", "DK" }, { "se", "SE" }, { "no", "NO" }, { "fi", "FI" }, { "jp", "JP" },
            { "kr", "KR" }, { "cn", "CN" }, { "tw", "TW" }, { "hk", "HK" }, { "th", "TH" }, { "ph", "PH" },
            { "au", "AU" }, { "nz", "NZ" }, { "ca", "CA" }, { "mx", "MX" }, { "ar", "AR" }, { "co", "CO" },
            { "cl", "CL" }, { "za", "ZA" }, { "gr", "GR" }, { "tr", "TR" }, { "ie", "IE" }, { "lv", "LV" },
            { "lt", "LT" }, { "ee", "EE" }, { "bg", "BG" }, { "hr", "HR" }, { "si", "SI" }, { "rs", "RS" },
            { "us", "US" }, { "in", "IN" }, { "id", "ID" }, { "il", "IL" }
        };

        // "co" is excluded on purpose: plenty of sites use .co as a short .com
        private static readonly HashSet<string> GenericLookalikes = new(StringComparer.OrdinalIgnoreCase) { "co", "tv", "me", "io", "cc", "ws", "to", "fm", "xxx", "ai" };

        private static readonly Dictionary<string, string> LanguageCountries = new(StringComparer.OrdinalIgnoreCase)
        {
            { "de", "DE" }, { "ger", "DE" }, { "german", "DE" },
            { "nl", "NL" }, { "dut", "NL" }, { "dutch", "NL" },
            { "fr", "FR" }, { "fre", "FR" }, { "french", "FR" },
            { "es", "ES" }, { "spa", "ES" }, { "spanish", "ES" },
            { "it", "IT" }, { "ita", "IT" }, { "italian", "IT" },
            { "cs", "CZ" }, { "cze", "CZ" }, { "czech", "CZ" },
            { "hu", "HU" }, { "hun", "HU" }, { "hungarian", "HU" },
            { "pl", "PL" }, { "pol", "PL" }, { "polish", "PL" },
            { "ru", "RU" }, { "rus", "RU" }, { "russian", "RU" },
            { "ja", "JP" }, { "jpn", "JP" }, { "japanese", "JP" },
            { "ko", "KR" }, { "kor", "KR" }, { "korean", "KR" },
            { "zh", "CN" }, { "chi", "CN" }, { "chinese", "CN" },
            { "pt", "BR" }, { "por", "BR" }, { "portuguese", "BR" },
            { "sv", "SE" }, { "swe", "SE" }, { "swedish", "SE" },
            { "da", "DK" }, { "dan", "DK" }, { "danish", "DK" },
            { "no", "NO" }, { "nor", "NO" }, { "norwegian", "NO" },
            { "fi", "FI" }, { "fin", "FI" }, { "finnish", "FI" },
            { "th", "TH" }, { "tha", "TH" }, { "thai", "TH" }
        };

        public static string Resolve(string metadataCountry, string url, string language)
        {
            if (metadataCountry.IsNotNullOrWhiteSpace() && metadataCountry.Trim().Length == 2)
            {
                return metadataCountry.Trim().ToUpperInvariant();
            }

            return FromUrl(url) ?? FromLanguage(language);
        }

        public static string FromUrl(string url)
        {
            if (url.IsNullOrWhiteSpace())
            {
                return null;
            }

            var value = url.Trim();

            if (!value.Contains("://"))
            {
                value = "https://" + value;
            }

            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Host.IsNullOrWhiteSpace())
            {
                return null;
            }

            var labels = uri.Host.TrimEnd('.').Split('.');

            if (labels.Length < 2)
            {
                return null;
            }

            var tld = labels[^1];

            if (GenericLookalikes.Contains(tld))
            {
                return null;
            }

            return DomainCountries.TryGetValue(tld, out var country) ? country : null;
        }

        public static string FromLanguage(string language)
        {
            if (language.IsNullOrWhiteSpace())
            {
                return null;
            }

            return LanguageCountries.TryGetValue(language.Trim(), out var country) ? country : null;
        }
    }
}

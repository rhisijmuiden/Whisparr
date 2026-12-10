using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Core.MetadataSource;

namespace NzbDrone.Core.IndexerSearch.Definitions
{
    /// <summary>
    /// Search for complete site rips / packs of a site (a whole studio in one release).
    /// </summary>
    public class SiteRipSearchCriteria : SearchCriteriaBase
    {
        // Keywords that indexers commonly use for full-site releases.
        public static readonly IReadOnlyList<string> SearchKeywords = new[] { "siterip", "site rip", "pack" };

        private static readonly Regex SiteRipTitleRegex = new Regex(
            @"(?:\bsite[\s._-]?rip\b|\bsiterips?\b|\bmega[\s._-]?pack\b|\bpack\b|\bcomplete\b|\bcollection\b|\bfull[\s._-]?site\b|\b(?:19|20)\d{2}\s*[-_~]\s*(?:19|20)\d{2}\b)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public IEnumerable<string> GetSearchTerms()
        {
            return SceneTitles.Where(t => !string.IsNullOrWhiteSpace(t))
                              .Select(t => t.Trim())
                              .Distinct()
                              .SelectMany(t => SearchKeywords.Select(k => $"{t} {k}"));
        }

        /// <summary>
        /// True when the release mentions this site and looks like a full-site release.
        /// </summary>
        public bool IsSiteRipFor(string releaseTitle)
        {
            if (string.IsNullOrWhiteSpace(releaseTitle) || !SiteRipTitleRegex.IsMatch(releaseTitle))
            {
                return false;
            }

            var compactRelease = SiteSearchNormalizer.Compact(releaseTitle);

            return SceneTitles.Append(Series?.Title)
                              .Select(SiteSearchNormalizer.Compact)
                              .Where(t => t.Length >= 3)
                              .Any(t => compactRelease.Contains(t));
        }

        public override string ToString()
        {
            return $"[{Series.Title} : SiteRip]";
        }
    }
}

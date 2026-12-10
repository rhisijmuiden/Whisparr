using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Parser
{
    /// <summary>
    /// Last resort matching of a file to a scene by its title, across all years of a site.
    /// Used when the file name has no (correct) release date, so the normal date based matching fails.
    /// </summary>
    public static class SceneTitleMatcher
    {
        // Compact (letters and digits only) length a scene title needs before we trust a substring match,
        // short titles like "Hot" or "Wet" would otherwise match far too much.
        private const int MinimumTitleLength = 8;

        public static Episode FindBestMatch(IEnumerable<Episode> episodes, params string[] candidates)
        {
            var episodeList = episodes?.Where(e => e != null && e.Title.IsNotNullOrWhiteSpace()).ToList() ?? new List<Episode>();

            if (!episodeList.Any())
            {
                return null;
            }

            foreach (var candidate in candidates.Where(c => c.IsNotNullOrWhiteSpace()))
            {
                var match = FindBestMatch(episodeList, candidate);

                if (match != null)
                {
                    return match;
                }
            }

            return null;
        }

        private static Episode FindBestMatch(List<Episode> episodes, string candidate)
        {
            var compactCandidate = SiteSearchNormalizer.Compact(candidate);

            if (compactCandidate.Length < MinimumTitleLength)
            {
                return null;
            }

            var matches = episodes
                .Select(e => new { Episode = e, Title = SiteSearchNormalizer.Compact(e.Title) })
                .Where(m => m.Title.Length >= MinimumTitleLength && compactCandidate.Contains(m.Title))
                .Select(m => new
                {
                    m.Episode,
                    m.Title,
                    Performers = CountPerformers(m.Episode, compactCandidate)
                })
                .ToList();

            if (!matches.Any())
            {
                return null;
            }

            // Longest title wins ("Hot Summer Nights Part 2" over "Hot Summer Nights"), then most performers named in the file.
            var ranked = matches.OrderByDescending(m => m.Title.Length)
                                .ThenByDescending(m => m.Performers)
                                .ToList();

            var best = ranked[0];

            // Same title in several years (re-releases, series with recurring titles) can only be told apart by performers.
            var tied = ranked.Where(m => m.Title == best.Title && m.Performers == best.Performers).ToList();

            if (tied.Count > 1)
            {
                return null;
            }

            return best.Episode;
        }

        private static int CountPerformers(Episode episode, string compactCandidate)
        {
            if (episode.Actors == null)
            {
                return 0;
            }

            return episode.Actors
                          .Select(a => SiteSearchNormalizer.Compact(a.Name))
                          .Count(name => name.Length >= 4 && compactCandidate.Contains(name));
        }
    }
}

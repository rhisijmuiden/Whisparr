using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MetadataSource.StashDb
{
    /// <summary>
    /// Maps a scene StashDB knows onto one of the site's scenes from ThePornDB.
    /// Release date plus title is trusted first, then the title (with performers) across all years.
    /// </summary>
    public static class StashDbSceneMatcher
    {
        public static Episode FindMatch(IEnumerable<Episode> episodes, StashDbScene scene)
        {
            var episodeList = episodes?.Where(e => e != null).ToList() ?? new List<Episode>();

            if (scene == null || !episodeList.Any())
            {
                return null;
            }

            var compactTitle = SiteSearchNormalizer.Compact(scene.Title ?? string.Empty);

            if (TryParseDate(scene.Date, out var date))
            {
                var sameDay = episodeList.Where(e => e.AirDate.IsNotNullOrWhiteSpace() && TryParseDate(e.AirDate, out var airDate) && airDate == date).ToList();

                var titled = sameDay.Where(e => TitlesOverlap(compactTitle, SiteSearchNormalizer.Compact(e.Title ?? string.Empty))).ToList();

                if (titled.Count == 1)
                {
                    return titled[0];
                }

                // Only one scene on that day and StashDB agrees on the performers: safe even when the titles differ.
                if (sameDay.Count == 1 && SharesPerformer(sameDay[0], scene))
                {
                    return sameDay[0];
                }
            }

            var candidate = string.Join(" ", new[] { scene.Title }.Concat(scene.Performers ?? new List<string>()));

            return SceneTitleMatcher.FindBestMatch(episodeList, candidate);
        }

        private static bool TitlesOverlap(string a, string b)
        {
            if (a.Length < 4 || b.Length < 4)
            {
                return false;
            }

            return a == b || a.Contains(b) || b.Contains(a);
        }

        private static bool SharesPerformer(Episode episode, StashDbScene scene)
        {
            if (episode.Actors == null || scene.Performers == null)
            {
                return false;
            }

            var names = episode.Actors.Select(a => SiteSearchNormalizer.Compact(a.Name ?? string.Empty)).Where(n => n.Length >= 4).ToHashSet();

            return scene.Performers.Any(p => names.Contains(SiteSearchNormalizer.Compact(p)));
        }

        private static bool TryParseDate(string value, out DateTime date)
        {
            date = default;

            if (value.IsNullOrWhiteSpace())
            {
                return false;
            }

            var text = value.Length >= 10 ? value.Substring(0, 10) : value;

            return DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        }
    }
}

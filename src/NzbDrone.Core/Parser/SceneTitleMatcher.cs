using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Parser
{
    public class SceneTitleMatch
    {
        public static readonly SceneTitleMatch None = new SceneTitleMatch();

        /// <summary>The one scene that fits, or null.</summary>
        public Episode Episode { get; set; }

        /// <summary>When nothing fits uniquely: the scenes that fit equally well, so the user can be told which ones to pick from.</summary>
        public List<Episode> Candidates { get; set; } = new List<Episode>();
    }

    /// <summary>
    /// Last resort matching of a file to a scene by its title, across all years of a site.
    /// Used when the file name has no (correct) release date, so the normal date based matching fails.
    /// </summary>
    public static class SceneTitleMatcher
    {
        // Compact (letters and digits only) length a scene title needs before we trust a substring match,
        // short titles like "Hot" or "Wet" would otherwise match far too much.
        private const int MinimumTitleLength = 8;

        // Strict matching (the site is still unknown, so every scene of every site is a candidate):
        // a one word title such as "Amsterdam!" must cover at least this part of the name it is found in.
        private const double MinimumStrictCoverage = 0.5;
        private const int MinimumStrictMultiWordLength = 10;

        private static readonly Regex WordRegex = new Regex(@"[\p{L}\p{N}]{2,}", RegexOptions.Compiled);

        public static Episode FindBestMatch(IEnumerable<Episode> episodes, params string[] candidates)
        {
            return Match(episodes, false, candidates).Episode;
        }

        /// <summary>
        /// Like <see cref="FindBestMatch"/>, but for a lookup over the whole library: titles of one word only count
        /// when they are most of the name, so "Elvira in Amsterdam" does not land on another site's scene "Amsterdam!".
        /// </summary>
        public static Episode FindBestMatchStrict(IEnumerable<Episode> episodes, params string[] candidates)
        {
            return Match(episodes, true, candidates).Episode;
        }

        public static SceneTitleMatch Match(IEnumerable<Episode> episodes, bool strict, params string[] candidates)
        {
            var episodeList = episodes?.Where(e => e != null && e.Title.IsNotNullOrWhiteSpace()).ToList() ?? new List<Episode>();

            if (!episodeList.Any() || candidates == null)
            {
                return SceneTitleMatch.None;
            }

            SceneTitleMatch ambiguous = null;

            foreach (var candidate in candidates.Where(c => c.IsNotNullOrWhiteSpace()))
            {
                var match = Match(episodeList, candidate, strict);

                if (match.Episode != null)
                {
                    return match;
                }

                if (ambiguous == null && match.Candidates.Any())
                {
                    ambiguous = match;
                }
            }

            return ambiguous ?? SceneTitleMatch.None;
        }

        /// <summary>
        /// Several scenes on one date: pick the one whose performers are named in the file or folder name.
        /// Returns null when no scene, or more than one scene, has the most performers named.
        /// </summary>
        public static Episode FindByPerformers(IEnumerable<Episode> episodes, params string[] candidates)
        {
            var episodeList = episodes?.Where(e => e != null).ToList() ?? new List<Episode>();
            var compactCandidates = (candidates ?? Array.Empty<string>()).Where(c => c.IsNotNullOrWhiteSpace())
                                                                 .Select(SiteSearchNormalizer.Compact)
                                                                 .ToList();

            if (!episodeList.Any() || !compactCandidates.Any())
            {
                return null;
            }

            var ranked = episodeList.Select(e => new { Episode = e, Performers = compactCandidates.Max(c => CountPerformers(e, c)) })
                                    .Where(m => m.Performers > 0)
                                    .OrderByDescending(m => m.Performers)
                                    .ToList();

            if (!ranked.Any() || (ranked.Count > 1 && ranked[1].Performers == ranked[0].Performers))
            {
                return null;
            }

            return ranked[0].Episode;
        }

        /// <summary>
        /// The scene title did not match: pick the scene by the performers named in the file or folder name.
        /// A date in the name narrows it down first; without one, the scene must be the only one with that
        /// many named performers and have at least <paramref name="minimumPerformers"/> of them.
        /// </summary>
        public static Episode FindByPerformersOnly(IEnumerable<Episode> episodes, string airDate, int minimumPerformers, params string[] candidates)
        {
            var episodeList = episodes?.Where(e => e != null).ToList() ?? new List<Episode>();
            var compactCandidates = (candidates ?? Array.Empty<string>()).Where(c => c.IsNotNullOrWhiteSpace())
                                                                 .Select(SiteSearchNormalizer.Compact)
                                                                 .ToList();

            if (!episodeList.Any() || !compactCandidates.Any())
            {
                return null;
            }

            var ranked = episodeList.Select(e => new { Episode = e, Performers = compactCandidates.Max(c => CountPerformers(e, c)) })
                                    .Where(m => m.Performers > 0)
                                    .OrderByDescending(m => m.Performers)
                                    .ToList();

            if (!ranked.Any())
            {
                return null;
            }

            if (airDate.IsNotNullOrWhiteSpace())
            {
                var sameDay = ranked.Where(m => m.Episode.AirDate == airDate).ToList();

                if (sameDay.Count == 1)
                {
                    return sameDay[0].Episode;
                }

                if (sameDay.Count > 1)
                {
                    return sameDay[0].Performers > sameDay[1].Performers ? sameDay[0].Episode : null;
                }

                // Date in the name but none of these scenes is on it: narrow to the same year
                if (airDate.Length >= 4)
                {
                    var year = airDate.Substring(0, 4);
                    var sameYear = ranked.Where(m => m.Episode.AirDate != null && m.Episode.AirDate.StartsWith(year)).ToList();

                    if (sameYear.Count == 1 || (sameYear.Count > 1 && sameYear[0].Performers > sameYear[1].Performers))
                    {
                        return sameYear[0].Performers >= minimumPerformers ? sameYear[0].Episode : null;
                    }
                }
            }

            var best = ranked[0];

            if (best.Performers < minimumPerformers || (ranked.Count > 1 && ranked[1].Performers == best.Performers))
            {
                return null;
            }

            return best.Episode;
        }

        /// <summary>
        /// The scenes that have the most performers named, when that is more than one scene: the file is one of these.
        /// </summary>
        public static List<Episode> FindTiedByPerformers(IEnumerable<Episode> episodes, params string[] candidates)
        {
            var compactCandidates = (candidates ?? Array.Empty<string>()).Where(c => c.IsNotNullOrWhiteSpace())
                                                                 .Select(SiteSearchNormalizer.Compact)
                                                                 .ToList();

            if (episodes == null || !compactCandidates.Any())
            {
                return new List<Episode>();
            }

            var best = episodes.Where(e => e != null)
                               .GroupBy(e => compactCandidates.Max(c => CountPerformers(e, c)))
                               .Where(g => g.Key > 0)
                               .OrderByDescending(g => g.Key)
                               .FirstOrDefault();

            return best?.ToList() ?? new List<Episode>();
        }

        private static SceneTitleMatch Match(List<Episode> episodes, string candidate, bool strict)
        {
            var compactCandidate = SiteSearchNormalizer.Compact(candidate);

            if (compactCandidate.Length < MinimumTitleLength)
            {
                return SceneTitleMatch.None;
            }

            var matches = episodes
                .Select(e => new { Episode = e, Title = SiteSearchNormalizer.Compact(e.Title) })
                .Where(m => m.Title.Length >= MinimumTitleLength && compactCandidate.Contains(m.Title))
                .Where(m => !strict || IsStrongMatch(m.Episode.Title, m.Title, compactCandidate))
                .Select(m => new
                {
                    m.Episode,
                    m.Title,
                    Performers = CountPerformers(m.Episode, compactCandidate)
                })
                .ToList();

            if (!matches.Any())
            {
                return SceneTitleMatch.None;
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
                return new SceneTitleMatch { Candidates = tied.Select(m => m.Episode).ToList() };
            }

            return new SceneTitleMatch { Episode = best.Episode };
        }

        private static bool IsStrongMatch(string title, string compactTitle, string compactCandidate)
        {
            var words = WordRegex.Matches(title).Count;

            if (words >= 2 && compactTitle.Length >= MinimumStrictMultiWordLength)
            {
                return true;
            }

            return compactTitle.Length >= compactCandidate.Length * MinimumStrictCoverage;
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

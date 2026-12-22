using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Parser
{
    /// <summary>
    /// Word based comparison of a file name with the scenes of its site. Finds the scene when the title is written
    /// slightly differently, and otherwise ranks the scenes that come closest so the user can pick one.
    /// </summary>
    public static class SceneSuggester
    {
        public const int MaximumSuggestions = 10;

        private const int MinimumWordsForMatch = 3;
        private const double MinimumWordCoverage = 0.8;

        private static readonly Regex WordRegex = new Regex(@"[\p{L}\p{N}]+", RegexOptions.Compiled);

        private static readonly Regex PerformerSeparatorRegex = new Regex(@"[\s._]+and[\s._]+|[&,]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // "Part Two" and "Part II" are part 2. No "i", "v" and "x": those are ordinary words too.
        private static readonly Dictionary<string, string> NumberWords = new Dictionary<string, string>
        {
            { "one", "1" }, { "two", "2" }, { "three", "3" }, { "four", "4" }, { "five", "5" }, { "six", "6" }, { "seven", "7" }, { "eight", "8" }, { "nine", "9" }, { "ten", "10" },
            { "ii", "2" }, { "iii", "3" }, { "iv", "4" }, { "vi", "6" }, { "vii", "7" }, { "viii", "8" }, { "ix", "9" }
        };

        // Quality and packaging words, and words too common to say anything about a scene
        private static readonly HashSet<string> NoiseWords = new HashSet<string>
        {
            "480p", "540p", "720p", "1080p", "2160p", "4k", "uhd", "fhd", "hd", "sd", "hd1080p", "hd720p", "xxx", "mp4", "mkv", "wmv", "avi",
            "x264", "x265", "h264", "h265", "hevc", "web", "webdl", "webrip", "dl", "rip", "siterip",
            "the", "and", "with", "for", "her", "his", "from", "a", "an", "of", "in", "on", "to", "by", "is", "my", "at"
        };

        /// <summary>
        /// The one scene whose title uses the same words as the name ("Redhead Cherry Pounded Raw" for
        /// "Redhead Cherry Candle Pounded Raw"). Words of the site name and the scene's performers may be missing on
        /// either side. Apart from that only one side may have an extra word, never a different one, and only one scene may fit.
        /// </summary>
        public static Episode FindByTitleWords(IEnumerable<Episode> episodes, string siteTitle, params string[] names)
        {
            var episodeList = Usable(episodes);

            foreach (var name in Names(names))
            {
                var words = GetWords(RemoveSiteName(name, siteTitle));
                var matches = episodeList.Where(e => HasSameWords(e, siteTitle, words)).Take(2).ToList();

                if (matches.Count == 1)
                {
                    return matches[0];
                }
            }

            return null;
        }

        /// <summary>
        /// The scenes that come closest, best first. Performers count most, then title words, then the length of the video.
        /// A partial hit ("Wine Flaming" for "Wine Flame") only counts when the length fits too.
        /// </summary>
        public static List<Episode> Suggest(IEnumerable<Episode> episodes, string siteTitle, TimeSpan? runTime, params string[] names)
        {
            var cleanNames = Names(names).Select(n => RemoveSiteName(n, siteTitle)).ToList();
            var words = cleanNames.SelectMany(GetWords).ToHashSet();
            var compactNames = cleanNames.Select(SiteSearchNormalizer.Compact).ToList();
            var siteWords = GetWords(siteTitle);

            // "Site 07": nothing in the name to go by, so the length is all there is
            var nameSaysNothing = !words.Any(w => !siteWords.Contains(w) && !w.All(char.IsDigit));

            return Usable(episodes)
                .Select(e => new { Episode = e, Score = Score(e, siteWords, words, compactNames, runTime, nameSaysNothing) })
                .Where(s => s.Score > 0)
                .OrderByDescending(s => s.Score)
                .ThenBy(s => RunTimeDifference(s.Episode, runTime) ?? double.MaxValue)
                .Take(MaximumSuggestions)
                .Select(s => s.Episode)
                .ToList();
        }

        /// <summary>The only scene as long as the video, when every other one is clearly shorter or longer.</summary>
        public static Episode FindByRunTime(IReadOnlyCollection<Episode> episodes, TimeSpan? runTime)
        {
            var close = episodes.Where(e => RunTimeDifference(e, runTime) is <= 2).Take(2).ToList();

            // A scene without a known length could just as well be the right one
            if (close.Count != 1 || episodes.Any(e => e.Runtime <= 0) || RunTimeDifference(close[0], runTime) > 1)
            {
                return null;
            }

            return close[0];
        }

        public static List<Episode> OrderByRunTime(IEnumerable<Episode> episodes, TimeSpan? runTime)
        {
            return episodes.OrderBy(e => RunTimeDifference(e, runTime) ?? double.MaxValue).ToList();
        }

        /// <summary>
        /// Takes the site name off the front, so a performer who is part of it ("Cherry Candle", "TadPoleXStudio")
        /// is not taken for a performer named in the file.
        /// </summary>
        public static string RemoveSiteName(string name, string siteTitle)
        {
            var compactSite = SiteSearchNormalizer.Compact(siteTitle);

            if (name.IsNullOrWhiteSpace() || compactSite.IsNullOrWhiteSpace())
            {
                return name;
            }

            for (var length = 1; length <= name.Length; length++)
            {
                var compact = SiteSearchNormalizer.Compact(name.Substring(0, length));

                if (compact == compactSite)
                {
                    var atWordEnd = length == name.Length || !char.IsLetterOrDigit(name[length]);

                    return atWordEnd ? name.Substring(length) : name;
                }

                if (compact.Length > compactSite.Length || !compactSite.StartsWith(compact))
                {
                    return name;
                }
            }

            return name;
        }

        /// <summary>
        /// "Jane Doe And Ann Smith" for a scene with only Jane Doe: probably another scene than the one found.
        /// </summary>
        public static bool NamesOtherPerformer(Episode episode, string nameWithoutSite)
        {
            if (nameWithoutSite.IsNullOrWhiteSpace())
            {
                return false;
            }

            var parts = PerformerSeparatorRegex.Split(nameWithoutSite);
            var known = GetWords(episode.Title);
            known.UnionWith(PerformerNames(episode).SelectMany(GetWords));

            return parts.Length > 1 && parts.Select(GetWords).Any(p => p.Count == 2 && !p.Any(known.Contains));
        }

        private static bool HasSameWords(Episode episode, string siteTitle, HashSet<string> nameWords)
        {
            var titleWords = GetWords(episode.Title);
            var optional = GetWords(siteTitle);
            optional.UnionWith(PerformerNames(episode).SelectMany(GetWords));

            var titleCore = titleWords.Where(w => !optional.Contains(w)).Select(NormalizeNumber).ToHashSet();
            var nameCore = nameWords.Where(w => !optional.Contains(w)).Select(NormalizeNumber).ToHashSet();

            // "Part 1" and "Part 2" differ in one word only, so numbers always have to be the same
            if (!titleCore.Where(IsNumber).ToHashSet().SetEquals(nameCore.Where(IsNumber)))
            {
                return false;
            }

            var shared = titleCore.Count(nameCore.Contains);

            return shared >= MinimumWordsForMatch &&
                   (shared == titleCore.Count || shared == nameCore.Count) &&
                   shared >= titleCore.Count * MinimumWordCoverage &&
                   shared >= nameCore.Count * MinimumWordCoverage;
        }

        private static int Score(Episode episode, HashSet<string> siteWords, HashSet<string> words, List<string> compactNames, TimeSpan? runTime, bool nameSaysNothing)
        {
            var performers = PerformerNames(episode).ToList();
            var fullPerformers = performers.Count(p => IsNamed(p, compactNames));
            var partialPerformers = performers.Count(p => !IsNamed(p, compactNames) && GetWords(p).Any(w => IsMeaningful(w, siteWords) && words.Contains(w)));
            var performerWords = performers.SelectMany(GetWords).ToHashSet();
            var titleWords = GetWords(episode.Title).Count(w => IsMeaningful(w, siteWords) && !performerWords.Contains(w) && words.Contains(w));
            var difference = RunTimeDifference(episode, runTime);
            var sameLength = difference is <= 1;

            if (fullPerformers == 0 && titleWords < 2 && !(sameLength && (partialPerformers + titleWords > 0 || nameSaysNothing)))
            {
                return 0;
            }

            return (fullPerformers * 10) + (titleWords * 3) + (partialPerformers * 2) + (sameLength ? 5 : difference is <= 2 ? 2 : 0);
        }

        private static double? RunTimeDifference(Episode episode, TimeSpan? runTime)
        {
            // Scene lengths are whole minutes
            return runTime.HasValue && runTime.Value > TimeSpan.Zero && episode.Runtime > 0
                ? Math.Abs(runTime.Value.TotalMinutes - episode.Runtime)
                : null;
        }

        private static bool IsNamed(string performer, List<string> compactNames)
        {
            var compact = SiteSearchNormalizer.Compact(performer);

            return compact.Length >= 4 && compactNames.Any(n => n.Contains(compact));
        }

        private static bool IsMeaningful(string word, HashSet<string> siteWords)
        {
            return word.Length >= 4 && !siteWords.Contains(word) && !IsNumber(word);
        }

        private static string NormalizeNumber(string word)
        {
            if (NumberWords.TryGetValue(word, out var number))
            {
                return number;
            }

            return IsNumber(word) ? word.TrimStart('0') : word;
        }

        private static bool IsNumber(string word)
        {
            return word.All(char.IsDigit);
        }

        private static IEnumerable<string> PerformerNames(Episode episode)
        {
            return episode.Actors?.Select(a => a.Name).Where(n => n.IsNotNullOrWhiteSpace()) ?? Enumerable.Empty<string>();
        }

        private static List<Episode> Usable(IEnumerable<Episode> episodes)
        {
            return episodes?.Where(e => e != null && e.Title.IsNotNullOrWhiteSpace()).ToList() ?? new List<Episode>();
        }

        private static IEnumerable<string> Names(string[] names)
        {
            return (names ?? Array.Empty<string>()).Where(n => n.IsNotNullOrWhiteSpace());
        }

        public static HashSet<string> GetWords(string value)
        {
            if (value.IsNullOrWhiteSpace())
            {
                return new HashSet<string>();
            }

            var plain = value.RemoveDiacritics().ToLowerInvariant().Replace("'", string.Empty).Replace("’", string.Empty);

            return WordRegex.Matches(plain).Select(m => m.Value).Where(w => !NoiseWords.Contains(w)).ToHashSet();
        }
    }
}

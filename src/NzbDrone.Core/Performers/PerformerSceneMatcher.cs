using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Performers
{
    /// <summary>
    /// Finds the scene of a followed performer that a release or file is about. Only the scenes of the performer are known,
    /// not the other scenes of the site. So site and date are not enough, the site can have another scene on that day:
    /// the title or a performer has to be named too.
    /// </summary>
    public static class PerformerSceneMatcher
    {
        private const int MinimumPerformerLength = 4;

        // Without the site a short title such as "Hot" proves nothing
        private const int MinimumTitleLengthWithoutSite = 8;

        private static readonly Regex BracketsRegex = new Regex(@"\([^)]*\)", RegexOptions.Compiled);

        public static Episode Find(IEnumerable<Episode> scenes, ParsedEpisodeInfo info, bool requireSite)
        {
            return FindAll(scenes, info, requireSite).SingleOrDefaultIfMany();
        }

        /// <summary>
        /// The rows of the one scene that fits. That are several rows when more than one performer of it is followed.
        /// </summary>
        public static List<Episode> FindAll(IEnumerable<Episode> scenes, ParsedEpisodeInfo info, bool requireSite)
        {
            if (scenes == null || info?.AirDate == null)
            {
                return new List<Episode>();
            }

            var ranked = scenes.Where(s => s.AirDate == info.AirDate)
                               .Select(s => new { Scene = s, Score = Score(s, info, requireSite) })
                               .Where(s => s.Score > 0)
                               .ToList();

            if (ranked.Empty())
            {
                return new List<Episode>();
            }

            var best = ranked.Max(s => s.Score);
            var found = ranked.Where(s => s.Score == best).Select(s => s.Scene).ToList();

            return found.Select(s => s.TvdbId).Distinct().Count() == 1 ? found : new List<Episode>();
        }

        private static Episode SingleOrDefaultIfMany(this List<Episode> scenes)
        {
            return scenes.Count == 1 ? scenes[0] : null;
        }

        private static int Score(Episode scene, ParsedEpisodeInfo info, bool requireSite)
        {
            var isSite = IsSite(scene.SiteTitle, info.SeriesTitle);

            if (requireSite && !isSite)
            {
                return 0;
            }

            var text = GetTextWithoutSite(info);
            var title = SiteSearchNormalizer.Compact(scene.Title);
            var hasTitle = title.Length > 0 && text.Contains(title) && (isSite || title.Length >= MinimumTitleLengthWithoutSite);
            var hasPerformer = isSite && GetNames(scene).Any(text.Contains);

            return (hasTitle ? 2 : 0) + (hasPerformer ? 1 : 0);
        }

        private static bool IsSite(string siteTitle, string releaseSite)
        {
            var site = SiteSearchNormalizer.Compact(releaseSite);

            return site.Length > 0 &&
                   siteTitle.IsNotNullOrWhiteSpace() &&
                   (site == SiteSearchNormalizer.Compact(siteTitle) || site == SiteSearchNormalizer.Compact(BracketsRegex.Replace(siteTitle, string.Empty)));
        }

        // A site can have the name of its performer, that says nothing about the scene
        private static string GetTextWithoutSite(ParsedEpisodeInfo info)
        {
            var text = SiteSearchNormalizer.Compact(info.ReleaseTitle.IsNullOrWhiteSpace() ? info.ReleaseTokens : info.ReleaseTitle);
            var site = SiteSearchNormalizer.Compact(info.SeriesTitle);
            var position = site.Length == 0 ? -1 : text.IndexOf(site, StringComparison.Ordinal);

            return position < 0 ? text : text.Remove(position, site.Length);
        }

        // The same man can be in several scenes of a site on one day, and releases hardly name them
        private static IEnumerable<string> GetNames(Episode scene)
        {
            var actors = scene.Actors ?? new List<Actor>();
            var named = actors.Any(a => a.Gender != Gender.Male) ? actors.Where(a => a.Gender != Gender.Male) : actors;

            return named.Select(a => SiteSearchNormalizer.Compact(a.Name)).Where(n => n.Length >= MinimumPerformerLength);
        }
    }
}

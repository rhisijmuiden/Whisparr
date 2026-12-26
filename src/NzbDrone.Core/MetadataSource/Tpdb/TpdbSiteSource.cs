using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MetadataSource.SkyHook.Resource;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MetadataSource.Tpdb
{
    public interface ITpdbSiteSource
    {
        ShowResource GetSite(int tpdbId);
        List<ShowResource> Search(string query);
        SiteSummary GetSummary(int tpdbId);
    }

    /// <summary>
    /// Sites and scenes straight from ThePornDB, in the shape of the Whisparr metadata server.
    /// </summary>
    public class TpdbSiteSource : ITpdbSiteSource
    {
        // ThePornDB ignores a filter it does not know and then sends every site, VerifySite catches that
        internal const string SiteFilterParameter = "site_id";

        private const string SitesResource = "sites";
        private const string ScenesResource = "scenes";
        private const string JavResource = "jav";
        private const int MaxSearchResults = 25;

        private readonly ITpdbApiClient _client;
        private readonly ISeriesService _seriesService;
        private readonly IEpisodeService _episodeService;
        private readonly Logger _logger;

        public TpdbSiteSource(ITpdbApiClient client, ISeriesService seriesService, IEpisodeService episodeService, Logger logger)
        {
            _client = client;
            _seriesService = seriesService;
            _episodeService = episodeService;
            _logger = logger;
        }

        public ShowResource GetSite(int tpdbId)
        {
            var show = TpdbResourceMapper.MapSite(FetchSite(tpdbId));
            var filter = SiteFilter(tpdbId);
            var scenes = _client.GetAll(ScenesResource, filter, p => VerifySite(p, tpdbId));

            if (scenes.Empty())
            {
                scenes = _client.GetAll(JavResource, filter, p => VerifySite(p, tpdbId));

                if (scenes.Any())
                {
                    show.Types.Add("JAV");
                }
            }

            var series = _seriesService.FindByTvdbId(tpdbId);

            VerifyNotShrunk(show, series, scenes.Count);

            show.Episodes = scenes.Select(TpdbResourceMapper.MapScene).ToList();
            show.Years = show.Episodes.Select(e => e.Year).Distinct().OrderBy(y => y).ToList();
            show.FirstAired = show.Episodes.Select(e => e.ReleaseDate).Where(d => d != null).Min();
            show.Slug = GetSlug(show, series);

            KeepLibraryDetails(show, series);

            _logger.Debug("ThePornDB has {0} scenes for {1}", scenes.Count, show.Title);

            return show;
        }

        public List<ShowResource> Search(string query)
        {
            var filter = new Dictionary<string, string> { ["q"] = query };

            return _client.GetPage(SitesResource, filter, 1, MaxSearchResults)
                          .Data
                          .Where(s => TpdbJson.SiteId(s) > 0 && TpdbJson.ToText(s["name"]) != null)
                          .Select(s =>
                          {
                              var show = TpdbResourceMapper.MapSite(s);
                              show.Slug = GetSlug(show, null);

                              return show;
                          })
                          .ToList();
        }

        /// <summary>
        /// Reads only the first and the last page: the site catalog asks this for thousands of sites.
        /// </summary>
        public SiteSummary GetSummary(int tpdbId)
        {
            var show = TpdbResourceMapper.MapSite(FetchSite(tpdbId));
            var resource = ScenesResource;
            var first = GetVerifiedPage(resource, tpdbId, 1);

            if (first.Data.Empty())
            {
                resource = JavResource;
                first = GetVerifiedPage(resource, tpdbId, 1);

                if (first.Data.Any())
                {
                    show.Types.Add("JAV");
                }
            }

            var last = first.LastPage > 1 ? GetVerifiedPage(resource, tpdbId, first.LastPage) : first;
            var firstDates = GetDates(first);
            var lastDates = GetDates(last);

            var summary = new SiteSummary
            {
                TpdbId = tpdbId,
                Network = show.Network,
                Types = show.Types,
                SceneCount = first.Total
            };

            // With more pages the outer dates are only right when the list runs from new to old.
            // No date is better than a wrong one: an old "latest scene" marks the site as ended.
            if (first.LastPage <= 1 || (IsNewestFirst(firstDates) && IsNewestFirst(lastDates) && firstDates.LastOrDefault() >= lastDates.FirstOrDefault()))
            {
                summary.LastRelease = firstDates.Any() ? firstDates.Max() : null;
                summary.FirstRelease = lastDates.Any() ? lastDates.Min() : null;
            }

            return summary;
        }

        private JObject FetchSite(int tpdbId)
        {
            JObject site;

            try
            {
                site = _client.GetItem(SitesResource, tpdbId.ToString());
            }
            catch (TpdbNotFoundException)
            {
                throw new SeriesNotFoundException(tpdbId, $"ThePornDB has no site with id {tpdbId}, it may have been removed.");
            }

            if (TpdbJson.SiteId(site) != tpdbId || TpdbJson.ToText(site["name"]) == null)
            {
                throw new TpdbInvalidAnswerException($"ThePornDB sent another site than site {tpdbId}.");
            }

            return site;
        }

        private TpdbPage GetVerifiedPage(string resource, int tpdbId, int pageNumber)
        {
            var page = _client.GetPage(resource, SiteFilter(tpdbId), pageNumber, TpdbListReader.PageSize);
            VerifySite(page, tpdbId);

            return page;
        }

        private static Dictionary<string, string> SiteFilter(int tpdbId)
        {
            return new Dictionary<string, string>
            {
                [SiteFilterParameter] = tpdbId.ToString(),
                [TpdbListReader.OrderParameter] = TpdbListReader.NewestReleaseFirst
            };
        }

        private static void VerifySite(TpdbPage page, int tpdbId)
        {
            if (page.Data.Any(s => TpdbResourceMapper.GetSiteId(s) != tpdbId))
            {
                throw new TpdbInvalidAnswerException($"ThePornDB sent scenes of other sites for site {tpdbId}, so its scene list cannot be used. Nothing was changed.");
            }
        }

        /// <summary>
        /// A refresh deletes the scenes that are not in the answer. ThePornDB hardly ever removes scenes, so when
        /// more than half of a site is gone (or all of it) the answer is wrong, not the library.
        /// </summary>
        private void VerifyNotShrunk(ShowResource show, Series series, int sceneCount)
        {
            if (series == null)
            {
                return;
            }

            // Movies are not in the scene list of a site
            var libraryCount = _episodeService.GetEpisodeBySeries(series.Id).Scenes().Count;

            if (sceneCount * 2 < libraryCount)
            {
                throw new TpdbInvalidAnswerException($"ThePornDB has {sceneCount} scenes for {show.Title}, but the library has {libraryCount}. Nothing was changed, to protect the scenes in the library.");
            }
        }

        // The slug is the address of the site page and has to be unique, names at ThePornDB are not
        private string GetSlug(ShowResource show, Series series)
        {
            if (series != null && series.TitleSlug.IsNotNullOrWhiteSpace())
            {
                return series.TitleSlug;
            }

            var slug = show.Title.ToUrlSlug();
            var owner = slug.IsNullOrWhiteSpace() ? null : _seriesService.FindByTitleSlug(slug);

            return slug.IsNullOrWhiteSpace() || (owner != null && owner.TvdbId != show.ForeignId)
                ? $"{slug}-{show.ForeignId}".Trim('-')
                : slug;
        }

        // ThePornDB does not have these for a site, a refresh would otherwise wipe what the Whisparr server gave earlier
        private static void KeepLibraryDetails(ShowResource show, Series series)
        {
            if (series == null)
            {
                return;
            }

            show.Genres = series.Genres ?? new List<string>();
            show.Runtime = series.Runtime;
            show.Status = series.Status == SeriesStatusType.Ended ? "ended" : null;
            show.ContentRating = series.Certification;
            show.Network ??= series.Network;
            show.OriginalLanguage = series.OriginalLanguage == null ? null : IsoLanguages.Get(series.OriginalLanguage)?.ThreeLetterCode;
        }

        private static List<DateTime> GetDates(TpdbPage page)
        {
            return page.Data.Select(s => TpdbJson.ToDate(s["date"])).Where(d => d.HasValue).Select(d => d.Value).ToList();
        }

        private static bool IsNewestFirst(List<DateTime> dates)
        {
            return dates.Any() && dates.Zip(dates.Skip(1), (newer, older) => newer >= older).All(ordered => ordered);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.ImportLists;
using NzbDrone.Core.ImportLists.TPDb;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MetadataSource.SkyHook;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Performers
{
    public interface IProvidePerformerInfo
    {
        Tuple<Series, List<Episode>> GetPerformerInfo(Series performer);
    }

    /// <summary>
    /// A followed performer in the shape of a site: everything that refreshes, searches and imports sites works for it too.
    /// </summary>
    public class PerformerInfoProxy : IProvidePerformerInfo
    {
        private readonly ITpdbApiClient _client;
        private readonly IEpisodeService _episodeService;
        private readonly IImportListFactory _importListFactory;
        private readonly IImportListStatusService _importListStatusService;
        private readonly Logger _logger;

        public PerformerInfoProxy(ITpdbApiClient client,
                                  IEpisodeService episodeService,
                                  IImportListFactory importListFactory,
                                  IImportListStatusService importListStatusService,
                                  Logger logger)
        {
            _client = client;
            _episodeService = episodeService;
            _importListFactory = importListFactory;
            _importListStatusService = importListStatusService;
            _logger = logger;
        }

        public Tuple<Series, List<Episode>> GetPerformerInfo(Series performer)
        {
            var follow = _importListFactory.All().FirstOrDefault(d => d.Settings is TPDbPerformerSettings s && performer.PerformerId.EqualsIgnoreCase(s.PerformerId?.Trim()));

            try
            {
                var info = Fetch(performer, follow?.Settings as TPDbPerformerSettings);

                if (follow != null)
                {
                    _importListStatusService.RecordSuccess(follow.Id);
                }

                return info;
            }
            catch (Exception)
            {
                // Shown with the performer
                if (follow != null)
                {
                    _importListStatusService.RecordFailure(follow.Id);
                }

                throw;
            }
        }

        private Tuple<Series, List<Episode>> Fetch(Series performer, TPDbPerformerSettings settings)
        {
            List<JObject> scenes;

            try
            {
                scenes = _client.GetAll($"performers/{Uri.EscapeDataString(performer.PerformerId)}/scenes", null);
            }
            catch (TpdbNotFoundException)
            {
                throw new SeriesNotFoundException(performer.TvdbId, $"ThePornDB has no performer with id {performer.PerformerId}, it may have been removed.");
            }

            VerifyNotShrunk(performer, scenes.Count);

            var excludedSites = settings?.ExcludedSiteIds?.ToHashSet() ?? new HashSet<int>();

            var episodes = scenes.Where(s => TpdbResourceMapper.GetSiteId(s) > 0 && !excludedSites.Contains(TpdbResourceMapper.GetSiteId(s).Value))
                                 .Select(MapScene)
                                 .ToList();

            var years = episodes.Select(e => e.SeasonNumber).Distinct().OrderBy(y => y).ToList();

            var info = new Series
            {
                TvdbId = performer.TvdbId,
                PerformerId = performer.PerformerId,

                // The folder and the address of the page have this name, it stays as it was followed
                Title = performer.Title,
                TitleSlug = performer.TitleSlug,
                CleanTitle = performer.CleanTitle,
                SortTitle = performer.SortTitle,
                Overview = performer.Overview,
                Images = performer.Images,
                OriginalLanguage = performer.OriginalLanguage,
                Status = SeriesStatusType.Continuing,
                Ratings = new Ratings(),
                Year = years.FirstOrDefault(y => y > 0),
                FirstAired = episodes.Where(e => e.AirDateUtc.HasValue).Select(e => e.AirDateUtc).Min(),
                Seasons = years.Select(SkyHookProxy.MapSeason).ToList()
            };

            AddDetails(info);

            _logger.Debug("ThePornDB has {0} scenes with {1}", episodes.Count, performer.Title);

            return Tuple.Create(info, episodes);
        }

        private static Episode MapScene(JObject scene)
        {
            var episode = SkyHookProxy.MapEpisode(TpdbResourceMapper.MapScene(scene));
            episode.SiteId = TpdbResourceMapper.GetSiteId(scene).Value;
            episode.SiteTitle = TpdbJson.ToText((scene["site"] as JObject)?["name"]);

            return episode;
        }

        // A refresh deletes the scenes that are not in the answer, see TpdbSiteSource
        private void VerifyNotShrunk(Series performer, int sceneCount)
        {
            var libraryCount = _episodeService.GetEpisodeBySeries(performer.Id).Scenes().Count;

            if (sceneCount * 2 < libraryCount)
            {
                throw new TpdbInvalidAnswerException($"ThePornDB has {sceneCount} scenes with {performer.Title}, but the library has {libraryCount}. Nothing was changed, to protect the scenes in the library.");
            }
        }

        // Only decoration, nothing has to wait for it
        private void AddDetails(Series info)
        {
            try
            {
                var performer = _client.GetItem("performers", info.PerformerId);
                var poster = TpdbJson.ToImageUrl(performer["image"]) ?? TpdbJson.ToImageUrl(performer["thumbnail"]) ?? TpdbJson.ToImageUrl(performer["face"]);

                info.Overview = TpdbJson.ToText(performer["bio"]) ?? info.Overview;

                if (poster != null)
                {
                    info.Images = new List<MediaCover.MediaCover> { new MediaCover.MediaCover(MediaCoverTypes.Poster, poster) };
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("Couldn't get the details of performer {0}: {1}", info.Title, ex.Message);
            }
        }
    }
}

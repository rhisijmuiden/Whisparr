using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Parser
{
    public interface IFindScenesByTitle
    {
        /// <summary>
        /// Finds the scene, in any site of the library, whose title appears in one of the candidates
        /// (file name, scene folder name, download name). Returns null when nothing or more than one scene fits.
        /// </summary>
        Episode FindScene(params string[] candidates);
    }

    public class SceneTitleLookupService : IFindScenesByTitle
    {
        private readonly ISeriesService _seriesService;
        private readonly IEpisodeService _episodeService;
        private readonly ICached<List<Episode>> _cache;
        private readonly Logger _logger;

        public SceneTitleLookupService(ISeriesService seriesService, IEpisodeService episodeService, ICacheManager cacheManager, Logger logger)
        {
            _seriesService = seriesService;
            _episodeService = episodeService;
            _cache = cacheManager.GetCache<List<Episode>>(GetType());
            _logger = logger;
        }

        public Episode FindScene(params string[] candidates)
        {
            if (candidates == null || candidates.All(c => c.IsNullOrWhiteSpace()))
            {
                return null;
            }

            // An import folder with many scene folders asks this once per folder/file, so keep the library in memory briefly.
            var episodes = _cache.Get("all", LoadAllEpisodes, TimeSpan.FromMinutes(5));
            var episode = SceneTitleMatcher.FindBestMatchStrict(episodes, candidates);

            if (episode != null)
            {
                _logger.Debug("Found scene '{0}' (site {1}) by title for '{2}'", episode.Title, episode.SeriesId, candidates.FirstOrDefault(c => c.IsNotNullOrWhiteSpace()));
            }

            return episode;
        }

        private List<Episode> LoadAllEpisodes()
        {
            var seriesIds = _seriesService.GetAllSeriesPaths().Keys.ToList();

            return seriesIds.Any() ? _episodeService.GetEpisodesBySeries(seriesIds) : new List<Episode>();
        }
    }
}

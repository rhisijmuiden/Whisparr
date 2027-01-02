using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Performers
{
    public interface IPerformerSceneService
    {
        /// <summary>The folder of the performer this release belongs in. With wantedOnly just when it has the scene or is waiting for it.</summary>
        Series FindPerformer(ParsedEpisodeInfo info, bool wantedOnly);

        /// <summary>The same scene in the folder of a followed performer, or null when it stays where it is.</summary>
        Episode FindInPerformerFolder(Episode scene);

        /// <summary>A scene is wanted in one place only, otherwise it would be downloaded twice.</summary>
        void SettleDoubles(int seriesId);
    }

    public class PerformerSceneService : IPerformerSceneService
    {
        private readonly IEpisodeRepository _episodeRepository;
        private readonly ISeriesRepository _seriesRepository;
        private readonly Logger _logger;

        public PerformerSceneService(IEpisodeRepository episodeRepository, ISeriesRepository seriesRepository, Logger logger)
        {
            _episodeRepository = episodeRepository;
            _seriesRepository = seriesRepository;
            _logger = logger;
        }

        public Series FindPerformer(ParsedEpisodeInfo info, bool wantedOnly)
        {
            if (info?.AirDate == null || info.MovieTpdbId.HasValue)
            {
                return null;
            }

            var scenes = PerformerSceneMatcher.FindAll(_episodeRepository.FindPerformerScenes(info.AirDate), info, true);

            if (scenes.Empty())
            {
                return null;
            }

            if (!wantedOnly)
            {
                return GetPerformers(scenes).GetValueOrDefault(scenes.PreferPerformerFolder().SeriesId);
            }

            var owner = GetOwner(scenes);

            return owner == null ? null : GetPerformers(scenes).GetValueOrDefault(owner.SeriesId);
        }

        public Episode FindInPerformerFolder(Episode scene)
        {
            if (scene.IsMovie || scene.IsPerformerScene || scene.HasFile || scene.TvdbId <= 0)
            {
                return null;
            }

            return GetOwner(_episodeRepository.FindScenesByTvdbId(scene.TvdbId).Where(e => e.IsPerformerScene).ToList());
        }

        public void SettleDoubles(int seriesId)
        {
            var doubles = _episodeRepository.FindDoubles(seriesId);

            if (doubles.Empty())
            {
                return;
            }

            var performers = GetPerformers(doubles);
            var unwanted = new List<int>();

            foreach (var scene in doubles.GroupBy(e => e.TvdbId))
            {
                var hasFile = scene.Any(e => e.HasFile);
                var owner = hasFile ? null : GetOwner(scene.Where(e => e.IsPerformerScene).ToList(), performers);

                if (hasFile || owner != null)
                {
                    unwanted.AddRange(scene.Where(e => e.Monitored && !e.HasFile && e.Id != owner?.Id).Select(e => e.Id));
                }
            }

            if (unwanted.Any())
            {
                _logger.Debug("{0} scenes are in the library or wanted in another folder already, not looking for them twice", unwanted.Count);
                _episodeRepository.SetMonitored(unwanted, false);
            }
        }

        private Episode GetOwner(List<Episode> performerScenes)
        {
            return performerScenes.Empty() ? null : GetOwner(performerScenes, GetPerformers(performerScenes));
        }

        private static Episode GetOwner(List<Episode> performerScenes, Dictionary<int, Series> performers)
        {
            return performerScenes.Where(e => e.HasFile || (e.Monitored && performers.TryGetValue(e.SeriesId, out var performer) && performer.Monitored))
                                  .PreferPerformerFolder();
        }

        private Dictionary<int, Series> GetPerformers(IEnumerable<Episode> scenes)
        {
            return _seriesRepository.Get(scenes.Where(e => e.IsPerformerScene).Select(e => e.SeriesId).Distinct().ToList()).ToDictionary(s => s.Id);
        }
    }
}

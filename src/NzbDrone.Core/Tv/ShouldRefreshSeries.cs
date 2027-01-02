using System;
using System.Linq;
using NLog;
using NzbDrone.Core.MetadataSource;

namespace NzbDrone.Core.Tv
{
    public interface ICheckIfSeriesShouldBeRefreshed
    {
        bool ShouldRefresh(Series series);
    }

    public class ShouldRefreshSeries : ICheckIfSeriesShouldBeRefreshed
    {
        // ThePornDB needs one request for every 25 scenes: a site with 5000 scenes is 200 requests, against 1 at the Whisparr server.
        // So once a day, and once a week for a site without new scenes. Just under a day, because the task runs every 12 hours.
        private static readonly TimeSpan ThePornDbInterval = TimeSpan.FromHours(20);
        private static readonly TimeSpan ThePornDbQuietInterval = TimeSpan.FromDays(7);
        private static readonly TimeSpan QuietAfter = TimeSpan.FromDays(90);

        private readonly IEpisodeService _episodeService;
        private readonly IMetadataSourceSelector _metadataSource;
        private readonly Logger _logger;

        public ShouldRefreshSeries(IEpisodeService episodeService, IMetadataSourceSelector metadataSource, Logger logger)
        {
            _episodeService = episodeService;
            _metadataSource = metadataSource;
            _logger = logger;
        }

        public bool ShouldRefresh(Series series)
        {
            try
            {
                if (series.LastInfoSync < DateTime.UtcNow.AddDays(-30))
                {
                    _logger.Trace("Series {0} last updated more than 30 days ago, should refresh.", series.Title);
                    return true;
                }

                if (series.LastInfoSync >= DateTime.UtcNow.AddHours(-6))
                {
                    _logger.Trace("Series {0} last updated less than 6 hours ago, should not be refreshed.",
                        series.Title);
                    return false;
                }

                if (series.MoviesOnly)
                {
                    _logger.Trace("Studio {0} only has movies, should not be refreshed.", series.Title);
                    return false;
                }

                if ((series.IsPerformer || _metadataSource.IsUsingThePornDb) && !IsDueAtThePornDb(series))
                {
                    _logger.Trace("Series {0} was refreshed recently enough for ThePornDB, should not be refreshed.", series.Title);
                    return false;
                }

                if (series.Status != SeriesStatusType.Ended)
                {
                    _logger.Trace("Series {0} is not ended, should refresh.", series.Title);
                    return true;
                }

                var lastEpisode = _episodeService.GetEpisodeBySeries(series.Id).Scenes().MaxBy(e => e.AirDateUtc);

                if (lastEpisode != null && lastEpisode.AirDateUtc > DateTime.UtcNow.AddDays(-30))
                {
                    _logger.Trace("Last episode in {0} aired less than 30 days ago, should refresh.", series.Title);
                    return true;
                }

                _logger.Trace("Series {0} ended long ago, should not be refreshed.", series.Title);
                return false;
            }
            catch (Exception e)
            {
                _logger.Error(e, "Unable to determine if series should refresh, will try to refresh.");
                return true;
            }
        }

        private static bool IsDueAtThePornDb(Series series)
        {
            var now = DateTime.UtcNow;
            var interval = series.LastAired > now - QuietAfter ? ThePornDbInterval : ThePornDbQuietInterval;

            return series.LastInfoSync == null || series.LastInfoSync < now - interval;
        }
    }
}

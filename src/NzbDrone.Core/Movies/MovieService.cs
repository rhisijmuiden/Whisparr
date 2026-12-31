using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Movies
{
    public class AddMovieOptions
    {
        // Only used when the studio is not in the library yet
        public string RootFolderPath { get; set; }
        public int QualityProfileId { get; set; }
        public bool Monitored { get; set; }
    }

    public interface IMovieService
    {
        List<Episode> GetMovies();
        Episode GetMovie(int id);
        Episode FindByTpdbId(int tpdbId);
        Episode AddMovie(int tpdbId, AddMovieOptions options);
        Episode AddMovie(MovieInfo info, AddMovieOptions options);
        void SetMonitored(int id, bool monitored);
        void DeleteMovie(int id, bool deleteFiles);
    }

    public class MovieService : IMovieService, IExecute<RefreshMoviesCommand>
    {
        // ThePornDB is down or refuses us, no use in asking for every other movie as well
        private const int MaximumFailuresInARow = 3;

        private readonly IProvideMovieInfo _movieInfo;
        private readonly IEpisodeService _episodeService;
        private readonly ISeriesService _seriesService;
        private readonly IAddSeriesService _addSeriesService;
        private readonly IMediaFileService _mediaFileService;
        private readonly IDeleteMediaFiles _mediaFileDeletionService;
        private readonly IRootFolderService _rootFolderService;
        private readonly IQualityProfileService _qualityProfileService;
        private readonly Logger _logger;

        private readonly object _addLock = new object();

        public MovieService(IProvideMovieInfo movieInfo,
                            IEpisodeService episodeService,
                            ISeriesService seriesService,
                            IAddSeriesService addSeriesService,
                            IMediaFileService mediaFileService,
                            IDeleteMediaFiles mediaFileDeletionService,
                            IRootFolderService rootFolderService,
                            IQualityProfileService qualityProfileService,
                            Logger logger)
        {
            _movieInfo = movieInfo;
            _episodeService = episodeService;
            _seriesService = seriesService;
            _addSeriesService = addSeriesService;
            _mediaFileService = mediaFileService;
            _mediaFileDeletionService = mediaFileDeletionService;
            _rootFolderService = rootFolderService;
            _qualityProfileService = qualityProfileService;
            _logger = logger;
        }

        public List<Episode> GetMovies()
        {
            return _episodeService.GetMovies();
        }

        public Episode GetMovie(int id)
        {
            var movie = _episodeService.GetEpisode(id);

            if (movie is not { IsMovie: true })
            {
                throw new ModelNotFoundException(typeof(Episode), id);
            }

            return movie;
        }

        public Episode FindByTpdbId(int tpdbId)
        {
            return _episodeService.FindMovie(tpdbId);
        }

        public Episode AddMovie(int tpdbId, AddMovieOptions options)
        {
            ThrowWhenInLibrary(tpdbId);

            var info = _movieInfo.GetMovie(tpdbId);

            if (info == null)
            {
                throw new NzbDroneClientException(HttpStatusCode.NotFound, $"ThePornDB has no movie with id {tpdbId}");
            }

            return AddMovie(info, options);
        }

        public Episode AddMovie(MovieInfo info, AddMovieOptions options)
        {
            lock (_addLock)
            {
                ThrowWhenInLibrary(info.TpdbId);

                if (info.StudioTpdbId <= 0 || info.StudioTitle.IsNullOrWhiteSpace())
                {
                    // A movie lives below its studio, there is no place for the few movies without one
                    throw new NzbDroneClientException(HttpStatusCode.BadRequest, $"ThePornDB doesn't know the studio of '{info.Title}', so it can't be added");
                }

                var studio = _seriesService.FindByTvdbId(info.StudioTpdbId) ?? AddStudio(info, options);

                var movie = new Episode
                {
                    ItemType = EpisodeItemType.Movie,
                    TvdbId = info.TpdbId,
                    SeriesId = studio.Id,
                    Monitored = options.Monitored,
                    Ratings = new Ratings()
                };

                Apply(info, movie);

                _logger.Info("Adding movie {0} of {1}", info, studio.Title);
                _episodeService.InsertMany(new List<Episode> { movie });

                return movie;
            }
        }

        public void SetMonitored(int id, bool monitored)
        {
            _episodeService.SetEpisodeMonitored(GetMovie(id).Id, monitored);
        }

        public void DeleteMovie(int id, bool deleteFiles)
        {
            // A movie added to this studio meanwhile would lose it
            lock (_addLock)
            {
                var movie = GetMovie(id);
                var studio = _seriesService.GetSeries(movie.SeriesId);

                if (movie.EpisodeFileId > 0 && _episodeService.GetEpisodesByFileId(movie.EpisodeFileId).All(e => e.Id == movie.Id))
                {
                    var file = _mediaFileService.Get(movie.EpisodeFileId);

                    if (deleteFiles)
                    {
                        _mediaFileDeletionService.DeleteEpisodeFile(studio, file);
                    }
                    else
                    {
                        // Only forget it, the file itself stays where it is
                        _mediaFileService.Delete(file, DeleteMediaFileReason.NoLinkedEpisodes);
                    }
                }

                _logger.Info("Deleting movie {0} of {1}", movie, studio.Title);
                _episodeService.DeleteMany(new List<Episode> { movie });

                if (studio.MoviesOnly && !_episodeService.GetEpisodeBySeries(studio.Id).Any())
                {
                    _logger.Info("Removing studio {0}, it was only there for this movie", studio.Title);
                    _seriesService.DeleteSeries(new List<int> { studio.Id }, false, false);
                }
            }
        }

        public void Execute(RefreshMoviesCommand message)
        {
            var movies = _episodeService.GetMovies();

            if (movies.Empty())
            {
                return;
            }

            if (!_movieInfo.HasApiKey)
            {
                _logger.Warn("Movies can't be refreshed without a ThePornDB API key");
                return;
            }

            var updated = 0;
            var failuresInARow = 0;

            foreach (var movie in movies)
            {
                _logger.ProgressTrace("Refreshing movie {0}", movie.Title);

                try
                {
                    var info = _movieInfo.GetMovie(movie.TvdbId);
                    failuresInARow = 0;

                    if (info == null)
                    {
                        _logger.Warn("Movie '{0}' ({1}) is no longer at ThePornDB, keeping what we have", movie.Title, movie.TvdbId);
                        continue;
                    }

                    // The file and the monitored flag can change while this runs, so start from the current row
                    var current = _episodeService.GetEpisode(movie.Id);
                    Apply(info, current);
                    _episodeService.UpdateEpisode(current);
                    updated++;
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Couldn't refresh movie '{0}'", movie.Title);

                    if (++failuresInARow >= MaximumFailuresInARow)
                    {
                        _logger.Warn("Stopping the refresh of movies after {0} failures in a row", failuresInARow);
                        break;
                    }
                }
            }

            _logger.ProgressInfo("Refreshed {0} of {1} movies", updated, movies.Count);
        }

        private void ThrowWhenInLibrary(int tpdbId)
        {
            if (_episodeService.FindMovie(tpdbId) is { } existing)
            {
                throw new NzbDroneClientException(HttpStatusCode.Conflict, $"'{existing.Title}' is already in your library");
            }
        }

        private Series AddStudio(MovieInfo info, AddMovieOptions options)
        {
            if (options.RootFolderPath.IsNullOrWhiteSpace() || _rootFolderService.All().None(r => r.Path.PathEquals(options.RootFolderPath)))
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, $"'{options.RootFolderPath}' is not a configured root folder");
            }

            if (!_qualityProfileService.Exists(options.QualityProfileId))
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, "Quality profile does not exist");
            }

            var title = info.StudioTitle;
            var slug = title.ToUrlSlug();

            if (slug.IsNullOrWhiteSpace())
            {
                slug = info.StudioTpdbId.ToString();
            }
            else if (_seriesService.FindByTitleSlug(slug) != null)
            {
                // Another site with this name has the folder and the address already. The part in brackets is not shown with a movie.
                title = $"{title} ({info.StudioTpdbId})";
                slug = $"{slug}-{info.StudioTpdbId}";
            }

            var details = GetStudioDetails(info);

            return _addSeriesService.AddSeries(new Series
            {
                TvdbId = info.StudioTpdbId,
                Title = title,
                TitleSlug = slug,
                Overview = details?.Overview,
                Network = details?.Network,
                Images = details?.Images ?? new List<MediaCover.MediaCover>(),
                Ratings = new Ratings(),
                RootFolderPath = options.RootFolderPath,
                QualityProfileId = options.QualityProfileId,
                MoviesOnly = true,

                // Its scenes are not followed, a movie has its own monitored flag
                Monitored = false,
                MonitorNewItems = NewItemMonitorTypes.None
            });
        }

        // Only decoration, the movie can be added without it
        private Series GetStudioDetails(MovieInfo info)
        {
            try
            {
                return _movieInfo.GetStudio(info.StudioTpdbId);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "No details for studio {0}", info.StudioTitle);
                return null;
            }
        }

        private static void Apply(MovieInfo info, Episode movie)
        {
            movie.Title = info.Title;
            movie.Overview = info.Overview;
            movie.Runtime = info.Runtime;
            movie.SeasonNumber = info.Year ?? MovieExtensions.UnknownYearSeason;
            movie.AirDate = info.ReleaseDate?.ToString(Episode.AIR_DATE_FORMAT, System.Globalization.CultureInfo.InvariantCulture);
            movie.AirDateUtc = info.ReleaseDate;
            movie.Genres = info.Genres ?? new List<string>();
            movie.Actors = info.Performers;
            movie.Images = info.Images;
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using System.Net;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.MetadataSource.SiteCatalog;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Tv;
using NzbDrone.SignalR;
using Whisparr.Http;
using Whisparr.Http.REST;
using BadRequestException = Whisparr.Http.REST.BadRequestException;

namespace Whisparr.Api.V3.Movies
{
    [V3ApiController]
    public class MovieController : RestController<MovieResource>,
                                   IHandle<EpisodeImportedEvent>,
                                   IHandle<EpisodeFileDeletedEvent>
    {
        private readonly IMovieService _movieService;
        private readonly IProvideMovieInfo _movieInfo;
        private readonly ISeriesService _seriesService;
        private readonly IMediaFileService _mediaFileService;
        private readonly ISiteCatalogService _siteCatalogService;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly IBroadcastSignalRMessage _signalRBroadcaster;

        public MovieController(IMovieService movieService,
                               IProvideMovieInfo movieInfo,
                               ISeriesService seriesService,
                               IMediaFileService mediaFileService,
                               ISiteCatalogService siteCatalogService,
                               IManageCommandQueue commandQueueManager,
                               IBroadcastSignalRMessage signalRBroadcaster)
        {
            _movieService = movieService;
            _movieInfo = movieInfo;
            _seriesService = seriesService;
            _mediaFileService = mediaFileService;
            _siteCatalogService = siteCatalogService;
            _commandQueueManager = commandQueueManager;
            _signalRBroadcaster = signalRBroadcaster;
        }

        protected override MovieResource GetResourceById(int id)
        {
            return MapToResource(_movieService.GetMovie(id));
        }

        [HttpGet]
        [Produces("application/json")]
        public List<MovieResource> GetMovies()
        {
            return MapToResource(_movieService.GetMovies());
        }

        [HttpGet("lookup")]
        [Produces("application/json")]
        public List<MovieResource> Lookup([FromQuery] string term)
        {
            if (!_movieInfo.HasApiKey)
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, "Searching for movies needs a ThePornDB API key. Add one under Settings > Metadata Source.");
            }

            var results = Search(term?.Trim());
            var found = results.Select(r => r.TpdbId).ToHashSet();
            var library = MapToResource(_movieService.GetMovies().Where(m => found.Contains(m.TvdbId)).ToList()).DistinctBy(m => m.TpdbId).ToDictionary(m => m.TpdbId);
            var studios = new Dictionary<int, NzbDrone.Core.Tv.Series>();

            foreach (var studioId in results.Select(r => r.StudioTpdbId).Where(i => i > 0).Distinct())
            {
                studios[studioId] = _seriesService.FindByTvdbId(studioId);
            }

            var languages = GetStudioLanguages(results.Where(r => !library.ContainsKey(r.TpdbId)).Select(r => r.StudioTpdbId));

            return results.Select(r => library.GetValueOrDefault(r.TpdbId) ?? r.ToResource(studios.GetValueOrDefault(r.StudioTpdbId), languages.GetValueOrDefault(r.StudioTpdbId))).ToList();
        }

        private List<MovieInfo> Search(string term)
        {
            if (term.IsNullOrWhiteSpace())
            {
                return new List<MovieInfo>();
            }

            foreach (var prefix in new[] { "tpdb:", "tpdbid:" })
            {
                if (term.StartsWithIgnoreCase(prefix))
                {
                    var movie = int.TryParse(term.Substring(prefix.Length).Trim(), out var tpdbId) && tpdbId > 0 ? _movieInfo.GetMovie(tpdbId) : null;

                    return movie == null ? new List<MovieInfo>() : new List<MovieInfo> { movie };
                }
            }

            return _movieInfo.Search(term);
        }

        [HttpPost]
        [Consumes("application/json")]
        [Produces("application/json")]
        [ProducesResponseType(typeof(MovieResource), 201)]
        public ActionResult<MovieResource> AddMovie([FromBody] AddMovieResource resource)
        {
            if (resource == null || resource.TpdbId <= 0)
            {
                throw new ValidationException(new List<ValidationFailure> { new ValidationFailure("TpdbId", "Must be the number of a movie at ThePornDB") });
            }

            var movie = _movieService.AddMovie(resource.TpdbId, new AddMovieOptions
            {
                RootFolderPath = resource.RootFolderPath,
                QualityProfileId = resource.QualityProfileId,
                Monitored = resource.Monitored
            });

            if (resource.SearchForMovie)
            {
                _commandQueueManager.Push(new EpisodeSearchCommand(new List<int> { movie.Id }), trigger: CommandTrigger.Manual);
            }

            var added = MapToResource(movie);
            Broadcast(ModelAction.Created, added);

            return Created($"{Request.PathBase}/api/v3/movie/{movie.Id}", added);
        }

        [HttpPut("{id:int}")]
        [Consumes("application/json")]
        [Produces("application/json")]
        public ActionResult<MovieResource> UpdateMovie([FromRoute] int id, [FromBody] UpdateMovieResource resource)
        {
            if (resource == null)
            {
                throw new BadRequestException("Request body can't be empty");
            }

            try
            {
                _movieService.SetMonitored(id, resource.Monitored);
            }
            catch (ModelNotFoundException)
            {
                return NotFound();
            }

            var updated = GetResourceById(id);
            Broadcast(ModelAction.Updated, updated);

            return Accepted(updated);
        }

        [HttpDelete("{id:int}")]
        public ActionResult DeleteMovie([FromRoute] int id, [FromQuery] bool deleteFiles = false)
        {
            try
            {
                _movieService.DeleteMovie(id, deleteFiles);
            }
            catch (ModelNotFoundException)
            {
                return NotFound();
            }

            Broadcast(ModelAction.Deleted, new MovieResource { Id = id });

            return Ok();
        }

        [HttpPost("refresh")]
        [Produces("application/json")]
        public object RefreshMovies()
        {
            var command = _commandQueueManager.Push(new RefreshMoviesCommand(), trigger: CommandTrigger.Manual);

            return new { command.Id };
        }

        private MovieResource MapToResource(Episode movie)
        {
            return MapToResource(new List<Episode> { movie }).Single();
        }

        private List<MovieResource> MapToResource(List<Episode> movies)
        {
            if (movies.Empty())
            {
                return new List<MovieResource>();
            }

            var studios = _seriesService.GetSeries(movies.Select(m => m.SeriesId).Distinct()).ToDictionary(s => s.Id);
            var fileIds = movies.Where(m => m.HasFile).Select(m => m.EpisodeFileId).Distinct().ToList();
            var files = fileIds.Any() ? _mediaFileService.GetFiles(fileIds).ToDictionary(f => f.Id) : new Dictionary<int, EpisodeFile>();

            var languages = GetStudioLanguages(studios.Values.Select(s => s.TvdbId));

            return movies.Select(m =>
            {
                var studio = studios.GetValueOrDefault(m.SeriesId);

                return m.ToMovieResource(studio, files.GetValueOrDefault(m.EpisodeFileId), languages.GetValueOrDefault(studio?.TvdbId ?? 0));
            }).ToList();
        }

        private Dictionary<int, string> GetStudioLanguages(IEnumerable<int> studioTpdbIds)
        {
            var ids = studioTpdbIds.Where(i => i > 0).Distinct().ToList();

            return ids.Any() ? _siteCatalogService.GetLanguages(ids) : new Dictionary<int, string>();
        }

        private void Broadcast(ModelAction action, MovieResource resource)
        {
            if (!_signalRBroadcaster.IsConnected)
            {
                return;
            }

            _signalRBroadcaster.BroadcastMessage(new SignalRMessage
            {
                Name = "movie",
                Body = new ResourceChangeMessage<MovieResource>(resource, action),
                Action = action
            });
        }

        [NonAction]
        public void Handle(EpisodeImportedEvent message)
        {
            BroadcastUpdated(message.EpisodeInfo.Episodes);
        }

        [NonAction]
        public void Handle(EpisodeFileDeletedEvent message)
        {
            BroadcastUpdated(message.EpisodeFile.Episodes.Value);
        }

        private void BroadcastUpdated(IEnumerable<Episode> episodes)
        {
            if (!_signalRBroadcaster.IsConnected)
            {
                return;
            }

            foreach (var movie in episodes.Movies())
            {
                Broadcast(ModelAction.Updated, GetResourceById(movie.Id));
            }
        }
    }
}

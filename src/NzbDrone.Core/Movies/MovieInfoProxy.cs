using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MetadataSource.Cache;
using NzbDrone.Core.MetadataSource.SkyHook;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Movies
{
    public interface IProvideMovieInfo
    {
        bool HasApiKey { get; }

        /// <summary>Null when ThePornDB has no movie with this id.</summary>
        MovieInfo GetMovie(int tpdbId);

        /// <summary>Name, description and images of a studio, without its scenes. Null when it is unknown.</summary>
        Series GetStudio(int tpdbId);
        List<MovieInfo> Search(string term);

        /// <summary>Lets ThePornDB take a file name apart, the best match comes first.</summary>
        List<MovieInfo> Parse(string name);
        List<MovieInfo> FindByOsHash(string osHash);
    }

    public class MovieInfoProxy : IProvideMovieInfo
    {
        private const string MoviesResource = "movies";
        private const string SitesResource = "sites";
        private const string CacheArea = "tpdb-movies";
        private const int PageSize = 25;

        private readonly ITpdbApiClient _apiClient;
        private readonly IConfigService _configService;
        private readonly IMetadataResponseCache _cache;
        private readonly Logger _logger;

        public MovieInfoProxy(ITpdbApiClient apiClient, IConfigService configService, IMetadataResponseCache cache, Logger logger)
        {
            _apiClient = apiClient;
            _configService = configService;
            _cache = cache;
            _logger = logger;
        }

        public bool HasApiKey => _configService.TpdbApiKey.IsNotNullOrWhiteSpace();

        public MovieInfo GetMovie(int tpdbId)
        {
            EnsureApiKey();

            var movie = Map(GetItem(MoviesResource, tpdbId));

            if (movie != null && movie.TpdbId != tpdbId)
            {
                // A refresh would write the details of another movie over this one
                _logger.Warn("ThePornDB sent movie {0} when asked for {1}", movie, tpdbId);
                return null;
            }

            return movie;
        }

        public Series GetStudio(int tpdbId)
        {
            EnsureApiKey();

            var site = GetItem(SitesResource, tpdbId);

            if (site == null || TpdbJson.SiteId(site) != tpdbId)
            {
                return null;
            }

            var studio = TpdbResourceMapper.MapSite(site);

            return new Series
            {
                TvdbId = tpdbId,
                Title = MovieExtensions.CleanStudioName(studio.Title),
                Overview = studio.Overview,
                Network = studio.Network,
                Images = studio.Images.Select(SkyHookProxy.MapImage).ToList()
            };
        }

        private JObject GetItem(string resource, int tpdbId)
        {
            try
            {
                return _apiClient.GetItem(resource, tpdbId.ToString(CultureInfo.InvariantCulture));
            }
            catch (TpdbNotFoundException)
            {
                return null;
            }
        }

        public List<MovieInfo> Search(string term)
        {
            return GetPage(new Dictionary<string, string> { { "q", term } });
        }

        public List<MovieInfo> Parse(string name)
        {
            return GetPage(new Dictionary<string, string> { { "parse", name } });
        }

        public List<MovieInfo> FindByOsHash(string osHash)
        {
            return GetPage(new Dictionary<string, string> { { "hash", osHash }, { "hashType", "OSHASH" } });
        }

        private List<MovieInfo> GetPage(Dictionary<string, string> query)
        {
            EnsureApiKey();

            // Scanning a watch folder again, or trying to import by hand, asks the same questions
            var key = string.Join("&", query.Select(q => $"{q.Key}={q.Value}"));

            return _cache.Get(CacheArea, key, () => FetchPage(query)).ToList();
        }

        private List<MovieInfo> FetchPage(Dictionary<string, string> query)
        {
            var page = _apiClient.GetPage(MoviesResource, query, 1, PageSize);

            return (page?.Data ?? new List<JObject>()).Select(Map)
                                                      .Where(m => m != null)
                                                      .DistinctBy(m => m.TpdbId)
                                                      .ToList();
        }

        private void EnsureApiKey()
        {
            if (!HasApiKey)
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, "Movies need a ThePornDB API key. Add one under Settings > Metadata Source.");
            }
        }

        private MovieInfo Map(JObject item)
        {
            if (item == null)
            {
                return null;
            }

            var id = TpdbJson.ItemId(item);
            var title = TpdbJson.ToText(item["title"]);

            if (id == null || title == null)
            {
                _logger.Debug("Skipping a movie from ThePornDB without id or title");
                return null;
            }

            var site = item["site"] as JObject;

            return new MovieInfo
            {
                TpdbId = id.Value,
                Title = title,
                Overview = TpdbJson.ToText(item["description"]),
                ReleaseDate = TpdbJson.ToDate(item["date"]),
                Runtime = TpdbJson.DurationToMinutes(item["duration"]),
                StudioTpdbId = TpdbResourceMapper.GetSiteId(item) ?? 0,
                StudioTitle = MovieExtensions.CleanStudioName(TpdbJson.ToText(site?["name"])),
                StudioShortName = TpdbJson.ToText(site?["short_name"]),
                Genres = TpdbJson.ToNames(item["tags"]),
                Performers = TpdbResourceMapper.MapPerformers(item).Select(SkyHookProxy.MapActors).ToList(),
                Images = MapImages(item)
            };
        }

        private static List<MediaCover.MediaCover> MapImages(JObject item)
        {
            var images = new List<MediaCover.MediaCover>();

            // The full size is needlessly big for a poster on the page
            var poster = TpdbJson.ToImageUrl((item["posters"] as JObject)?["large"]) ?? TpdbJson.ToImageUrl(item["posters"]) ?? TpdbJson.ToImageUrl(item["poster"]) ?? TpdbJson.ToImageUrl(item["image"]);
            var background = TpdbJson.ToImageUrl((item["background"] as JObject)?["large"]) ?? TpdbJson.ToImageUrl(item["background"]) ?? TpdbJson.ToImageUrl(item["back_image"]);

            if (poster != null)
            {
                images.Add(new MediaCover.MediaCover(MediaCoverTypes.Poster, poster));
            }

            if (background != null)
            {
                images.Add(new MediaCover.MediaCover(MediaCoverTypes.Screenshot, background));
            }

            return images;
        }
    }
}

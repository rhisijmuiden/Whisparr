using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Movies
{
    public interface IProvideMovieInfo
    {
        bool HasApiKey { get; }

        /// <summary>Null when ThePornDB has no movie with this id.</summary>
        MovieInfo GetMovie(int tpdbId);
        List<MovieInfo> Search(string term);

        /// <summary>Lets ThePornDB take a file name apart, the best match comes first.</summary>
        List<MovieInfo> Parse(string name);
        List<MovieInfo> FindByOsHash(string osHash);
    }

    public class MovieInfoProxy : IProvideMovieInfo
    {
        private const string Resource = "movies";
        private const int PageSize = 25;

        private readonly ITpdbApiClient _apiClient;
        private readonly IConfigService _configService;
        private readonly Logger _logger;

        public MovieInfoProxy(ITpdbApiClient apiClient, IConfigService configService, Logger logger)
        {
            _apiClient = apiClient;
            _configService = configService;
            _logger = logger;
        }

        public bool HasApiKey => _configService.TpdbApiKey.IsNotNullOrWhiteSpace();

        public MovieInfo GetMovie(int tpdbId)
        {
            EnsureApiKey();

            try
            {
                return Map(_apiClient.GetItem(Resource, tpdbId.ToString(CultureInfo.InvariantCulture)));
            }
            catch (HttpException ex) when (ex.Response?.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }
            catch (NzbDroneClientException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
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

            var page = _apiClient.GetPage(Resource, query, 1, PageSize);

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

            // "id" is a uuid, "_id" the number
            var id = GetInt(item, "_id") ?? GetInt(item, "id");
            var title = GetString(item, "title");

            if (id == null || title.IsNullOrWhiteSpace())
            {
                _logger.Debug("Skipping a movie from ThePornDB without id or title");
                return null;
            }

            var site = item["site"] as JObject;

            return new MovieInfo
            {
                TpdbId = id.Value,
                Title = title,
                Overview = GetString(item, "description"),
                ReleaseDate = GetDate(item, "date"),
                Runtime = ToMinutes(GetInt(item, "duration")),
                StudioTpdbId = GetInt(site, "id") ?? GetInt(item, "site_id") ?? 0,
                StudioTitle = MovieExtensions.CleanStudioName(GetString(site, "name")),
                StudioShortName = GetString(site, "short_name"),
                Performers = (item["performers"] as JArray)?.OfType<JObject>().Select(MapPerformer).Where(p => p != null).ToList() ?? new List<Actor>(),
                Images = MapImages(item)
            };
        }

        /// <summary>
        /// ThePornDB sends seconds. Anything under a minute (1 is common) means that the length is unknown.
        /// </summary>
        public static int ToMinutes(int? durationInSeconds)
        {
            return durationInSeconds is null or < 60 ? 0 : (int)Math.Round(durationInSeconds.Value / 60.0);
        }

        private static List<MediaCover.MediaCover> MapImages(JObject item)
        {
            var images = new List<MediaCover.MediaCover>();
            var poster = GetString(item["posters"], "large") ?? GetString(item["posters"], "full") ?? GetString(item, "poster") ?? GetString(item, "image");
            var background = GetString(item["background"], "large") ?? GetString(item["background"], "full") ?? GetString(item, "back_image");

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

        private static Actor MapPerformer(JObject item)
        {
            // The parent is the performer, the item itself the performer at this studio
            var parent = item["parent"] as JObject;
            var name = GetString(parent, "name") ?? GetString(item, "name");

            if (name == null)
            {
                return null;
            }

            var performer = new Actor
            {
                Name = name,
                TpdbId = GetInt(parent, "_id") ?? GetInt(item, "_id") ?? 0,
                Gender = MapGender(GetString(parent?["extras"], "gender") ?? GetString(item["extra"], "gender"))
            };

            var image = GetString(parent, "image") ?? GetString(item, "face") ?? GetString(item, "image");

            if (image != null)
            {
                performer.Images.Add(new MediaCover.MediaCover(MediaCoverTypes.Headshot, image));
            }

            return performer;
        }

        private static Gender MapGender(string gender)
        {
            return gender?.ToLowerInvariant() switch
            {
                "female" => Gender.Female,
                "male" => Gender.Male,
                _ => Gender.Other
            };
        }

        private static string GetString(JToken token, string key)
        {
            var value = (token as JObject)?[key] as JValue;
            var text = value?.Value == null ? null : Convert.ToString(value.Value, CultureInfo.InvariantCulture)?.Trim();

            return text.IsNullOrWhiteSpace() ? null : text;
        }

        private static int? GetInt(JToken token, string key)
        {
            var text = GetString(token, key);

            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value is >= 0 and <= int.MaxValue ? (int)value : null;
        }

        private static DateTime? GetDate(JObject item, string key)
        {
            var value = (item[key] as JValue)?.Value;

            if (value is DateTime date)
            {
                return DateTime.SpecifyKind(date.Date, DateTimeKind.Utc);
            }

            return DateTime.TryParse(value as string, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed) && parsed.Year > 1900
                ? parsed.Date
                : null;
        }
    }
}

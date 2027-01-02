using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MetadataSource.Cache;
using NzbDrone.Core.MetadataSource.SkyHook.Resource;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MetadataSource.SkyHook
{
    public class SkyHookProxy : IProvideSeriesInfo, ISearchForNewSeries, IProvideSiteSummary
    {
        private readonly ISiteSource _siteSource;
        private readonly Logger _logger;
        private readonly ISeriesService _seriesService;
        private readonly IMetadataResponseCache _cache;

        public const string SiteCacheArea = "site";
        public const string SiteSearchCacheArea = "site-search";

        public SkyHookProxy(ISiteSource siteSource,
                            ISeriesService seriesService,
                            IMetadataResponseCache cache,
                            Logger logger)
        {
            _siteSource = siteSource;
            _cache = cache;
            _logger = logger;
            _seriesService = seriesService;
        }

        public Tuple<Series, List<Episode>> GetSeriesInfo(int tvdbSeriesId)
        {
            // The resource is cached, the mapping runs every time so callers always get their own objects to change.
            var resource = _cache.Get(SiteCacheArea, tvdbSeriesId.ToString(), () => _siteSource.GetSite(tvdbSeriesId));

            var episodes = resource.Episodes.Select(MapEpisode);
            var series = MapSeries(resource);

            return new Tuple<Series, List<Episode>>(series, episodes.ToList());
        }

        public SiteSummary GetSiteSummary(int tpdbId)
        {
            return _siteSource.GetSummary(tpdbId);
        }

        public static SiteSummary MapSiteSummary(ShowResource show)
        {
            var releases = (show.Episodes ?? new List<EpisodeResource>())
                .Select(e => ParseReleaseDate(e.ReleaseDate))
                .Where(d => d.HasValue)
                .Select(d => d.Value)
                .ToList();

            return new SiteSummary
            {
                TpdbId = show.ForeignId,
                Status = show.Status,
                Country = show.Country,
                OriginalLanguage = show.OriginalLanguage,
                Network = show.Network,
                Genres = show.Genres ?? new List<string>(),
                Types = show.Types ?? new List<string>(),
                SceneCount = show.Episodes?.Count ?? 0,
                FirstRelease = releases.Count > 0 ? releases.Min() : null,
                LastRelease = releases.Count > 0 ? releases.Max() : null
            };
        }

        private static DateTime? ParseReleaseDate(string value)
        {
            if (value.IsNullOrWhiteSpace())
            {
                return null;
            }

            if (DateTime.TryParse(value, DateTimeFormatInfo.InvariantInfo, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
            {
                return date;
            }

            return null;
        }

        public List<Series> SearchForNewSeries(string title)
        {
            if (title.IsPathValid(PathValidationType.AnyOs))
            {
                throw new InvalidSearchTermException("Invalid search term '{0}'", title);
            }

            try
            {
                var lowerTitle = title.ToLowerInvariant();

                if (lowerTitle.StartsWith("tpdb:") || lowerTitle.StartsWith("tpdbid:"))
                {
                    var slug = lowerTitle.Split(':')[1].Trim();

                    if (slug.IsNullOrWhiteSpace() || slug.Any(char.IsWhiteSpace) || !int.TryParse(slug, out var tvdbId) || tvdbId <= 0)
                    {
                        return new List<Series>();
                    }

                    try
                    {
                        var existingSeries = _seriesService.FindByTvdbId(tvdbId);
                        if (existingSeries is { MoviesOnly: false })
                        {
                            return new List<Series> { existingSeries };
                        }

                        return new List<Series> { GetSeriesInfo(tvdbId).Item1 };
                    }
                    catch (SeriesNotFoundException)
                    {
                        return new List<Series>();
                    }
                }

                return SearchWithVariants(title);
            }
            catch (NzbDroneClientException)
            {
                // Already says what is wrong, such as a missing ThePornDB key
                throw;
            }
            catch (HttpException ex)
            {
                _logger.Warn(ex);
                throw new SkyHookException("Search for '{0}' failed. Unable to communicate with the metadata source.", ex, title);
            }
            catch (WebException ex)
            {
                _logger.Warn(ex);
                throw new SkyHookException("Search for '{0}' failed. Unable to communicate with the metadata source.", ex, title, ex.Message);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex);
                throw new SkyHookException("Search for '{0}' failed. Invalid response received from the metadata source.", ex, title);
            }
        }

        private List<Series> SearchWithVariants(string title)
        {
            var results = new List<ShowResource>();
            var seen = new HashSet<int>();
            var variants = SiteSearchNormalizer.GetQueryVariants(title);
            var compactQuery = SiteSearchNormalizer.Compact(SiteSearchNormalizer.Clean(title));
            HttpException firstError = null;

            foreach (var variant in variants)
            {
                List<ShowResource> found;

                try
                {
                    found = SearchSites(variant);
                }
                catch (HttpException ex)
                {
                    // Only fail the whole search when the primary query fails, extra variants are best effort.
                    if (results.Count == 0 && firstError == null)
                    {
                        firstError = ex;
                    }

                    _logger.Debug(ex, "Site search for variant '{0}' failed", variant);
                    continue;
                }

                foreach (var show in found.Where(s => s != null && seen.Add(s.ForeignId)))
                {
                    results.Add(show);
                }

                // Stop as soon as we have an exact (compact) hit, no need to hammer the API.
                if (compactQuery.Length > 0 && results.Any(s => SiteSearchNormalizer.Compact(s.Title) == compactQuery))
                {
                    break;
                }
            }

            if (results.Count == 0 && firstError != null)
            {
                throw firstError;
            }

            var comparer = new SearchSeriesComparer(SiteSearchNormalizer.Clean(title).IsNullOrWhiteSpace() ? title : SiteSearchNormalizer.Clean(title));

            return results.Select(MapSearchResult)
                          .OrderBy(s => s, comparer)
                          .ToList();
        }

        private List<ShowResource> SearchSites(string query)
        {
            return _cache.Get(SiteSearchCacheArea, query, () => _siteSource.Search(query));
        }

        private Series MapSearchResult(ShowResource show)
        {
            var series = _seriesService.FindByTvdbId(show.ForeignId);

            // A studio that is only there for its movies can still be added as a site, so it is not shown as one we have
            if (series == null || series.MoviesOnly)
            {
                series = MapSeries(show);
            }

            return series;
        }

        private Series MapSeries(ShowResource show)
        {
            var series = new Series();
            series.TvdbId = show.ForeignId;

            series.Title = show.Title;
            series.CleanTitle = Parser.Parser.CleanSeriesTitle(show.Title);
            series.SortTitle = SeriesTitleNormalizer.Normalize(show.Title, show.ForeignId);

            series.OriginalLanguage = show.OriginalLanguage.IsNotNullOrWhiteSpace() ?
                IsoLanguages.Find(show.OriginalLanguage.ToLower())?.Language ?? Language.English :
                Language.English;

            if (show.FirstAired != null)
            {
                series.FirstAired = DateTime.ParseExact(show.FirstAired, "yyyy-MM-dd", DateTimeFormatInfo.InvariantInfo, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
                series.Year = series.FirstAired.Value.Year;
            }

            series.Overview = show.Overview;

            if (show.Runtime != null)
            {
                series.Runtime = show.Runtime.Value;
            }

            series.Network = show.Network;

            series.TitleSlug = show.Slug;
            series.Status = MapSeriesStatus(show.Status);
            series.Ratings = MapRatings(show.Rating);
            series.Genres = show.Genres;

            if (show.ContentRating.IsNotNullOrWhiteSpace())
            {
                series.Certification = show.ContentRating.ToUpper();
            }

            var seasons = show.Episodes.Select(e => e.Year).Distinct().OrderBy(x => x);

            series.Year = seasons.FirstOrDefault(y => y > 0);
            series.Seasons = seasons.Select(MapSeason).ToList();
            series.Images = show.Images.Select(MapImage).ToList();
            series.Monitored = true;

            if (show.Types != null && show.Types.Any(t => t.Equals("JAV", StringComparison.OrdinalIgnoreCase)))
            {
                series.SeriesType = SeriesTypes.Jav;
            }

            return series;
        }

        internal static Actor MapActors(ActorResource arg)
        {
            var newActor = new Actor
            {
                Name = arg.Name,
                Character = arg.Character,
                Gender = MapGender(arg.Gender),
                TpdbId = arg.ForeignId
            };

            newActor.Images = arg.Images.Select(MapImage).ToList();

            return newActor;
        }

        private static Gender MapGender(string gender)
        {
            if (gender == null)
            {
                return Gender.Other;
            }

            var lowerGender = gender.ToLowerInvariant();

            switch (lowerGender)
            {
                case "female":
                    return Gender.Female;
                case "male":
                    return Gender.Male;
                default:
                    return Gender.Other;
            }
        }

        internal static Episode MapEpisode(EpisodeResource oracleEpisode)
        {
            var episode = new Episode();
            episode.TvdbId = oracleEpisode.ForeignId;
            episode.ExternalId = oracleEpisode.ExternalId;
            episode.Overview = oracleEpisode.Overview;
            episode.SeasonNumber = oracleEpisode.Year;
            episode.AbsoluteEpisodeNumber = oracleEpisode.AbsoluteEpisodeNumber;
            episode.Title = oracleEpisode.Title;
            episode.Runtime = oracleEpisode.Duration.GetValueOrDefault();

            episode.AirDate = oracleEpisode.ReleaseDate;
            episode.AirDateUtc = ParseReleaseDate(episode.AirDate);
            episode.Actors = oracleEpisode.Credits.Select(MapActors).ToList();

            episode.Ratings = new Ratings();

            // Don't include series fanart images as episode screenshot
            if (oracleEpisode.Image != null)
            {
                episode.Images.Add(new MediaCover.MediaCover(MediaCoverTypes.Screenshot, oracleEpisode.Image));
            }

            return episode;
        }

        internal static Season MapSeason(int seasonResource)
        {
            return new Season
            {
                SeasonNumber = seasonResource,
                Images = new List<MediaCover.MediaCover>(),
                Monitored = true
            };
        }

        private static SeriesStatusType MapSeriesStatus(string status)
        {
            if (status.IsNotNullOrWhiteSpace() && status.Equals("ended", StringComparison.InvariantCultureIgnoreCase))
            {
                return SeriesStatusType.Ended;
            }

            return SeriesStatusType.Continuing;
        }

        private static Ratings MapRatings(RatingResource rating)
        {
            if (rating == null)
            {
                return new Ratings();
            }

            return new Ratings
            {
                Votes = rating.Count,
                Value = rating.Value
            };
        }

        internal static MediaCover.MediaCover MapImage(ImageResource arg)
        {
            return new MediaCover.MediaCover
            {
                RemoteUrl = arg.Url,
                CoverType = MapCoverType(arg.CoverType)
            };
        }

        private static MediaCoverTypes MapCoverType(string coverType)
        {
            switch (coverType.ToLower())
            {
                case "logo":
                    return MediaCoverTypes.Logo;
                case "poster":
                    return MediaCoverTypes.Poster;
                case "banner":
                    return MediaCoverTypes.Banner;
                case "fanart":
                    return MediaCoverTypes.Fanart;
                case "clearlogo":
                    return MediaCoverTypes.Clearlogo;
                case "headshot":
                    return MediaCoverTypes.Headshot;
                default:
                    return MediaCoverTypes.Unknown;
            }
        }
    }
}

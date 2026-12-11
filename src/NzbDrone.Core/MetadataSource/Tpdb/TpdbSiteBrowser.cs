using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MetadataSource.Cache;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MetadataSource.Tpdb
{
    public interface IBrowseSites
    {
        SiteBrowsePage Browse(string term, int page, int pageSize);

        // One page of the raw site list, not cached, used to build the local site catalog
        SiteBrowsePage FetchListPage(int page, int pageSize);

        bool HasApiKey { get; }
    }

    public class SiteBrowsePage
    {
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int TotalRecords { get; set; }
        public int TotalPages { get; set; }
        public List<SiteBrowseItem> Records { get; set; } = new List<SiteBrowseItem>();

        // "catalog" when filtered locally, "live" when the catalog is still empty and ThePornDB is paged directly
        public string Source { get; set; } = "live";
        public SiteBrowseFacets Facets { get; set; } = new SiteBrowseFacets();
        public SiteCatalogStatus Catalog { get; set; } = new SiteCatalogStatus();
    }

    public class SiteBrowseFacets
    {
        public List<SiteFacet> Networks { get; set; } = new List<SiteFacet>();
        public List<SiteFacet> Countries { get; set; } = new List<SiteFacet>();
        public List<SiteFacet> Categories { get; set; } = new List<SiteFacet>();
        public List<SiteFacet> Languages { get; set; } = new List<SiteFacet>();
        public List<SiteFacet> Statuses { get; set; } = new List<SiteFacet>();
    }

    public class SiteFacet
    {
        public string Value { get; set; }
        public int Count { get; set; }
    }

    public class SiteCatalogStatus
    {
        public int TotalSites { get; set; }
        public int CheckedSites { get; set; }
        public DateTime? LastListRefresh { get; set; }
        public DateTime? LastDetailsRefresh { get; set; }
        public bool HasApiKey { get; set; }
    }

    public class SiteBrowseItem
    {
        public int TpdbId { get; set; }
        public string Title { get; set; }
        public string ShortName { get; set; }
        public string Network { get; set; }
        public string Url { get; set; }
        public string Logo { get; set; }
        public string Poster { get; set; }
        public string Favicon { get; set; }
        public bool InLibrary { get; set; }

        public string Country { get; set; }
        public string Language { get; set; }
        public List<string> Categories { get; set; } = new List<string>();

        // active, ended or unknown (not checked yet)
        public string Status { get; set; } = "unknown";

        // metadata (the metadata source says so) or noNewScenes (worked out from the newest scene)
        public string StatusReason { get; set; }
        public int? SceneCount { get; set; }
        public DateTime? FirstRelease { get; set; }
        public DateTime? LastRelease { get; set; }
        public bool DetailsChecked { get; set; }
    }

    public class TpdbApiKeyMissingException : NzbDroneClientException
    {
        public TpdbApiKeyMissingException()
            : base(HttpStatusCode.BadRequest, "A ThePornDB API key is required to browse sites. Add one under Settings > Metadata Source.")
        {
        }
    }

    /// <summary>
    /// Pages through the live site list of ThePornDB so users can browse every available site
    /// instead of having to guess the exact name for the lookup.
    /// </summary>
    public class TpdbSiteBrowser : IBrowseSites
    {
        private const string BaseUrl = "https://api.theporndb.net";
        private const int MaxPageSize = 100;

        private readonly IHttpClient _httpClient;
        private readonly IConfigService _configService;
        private readonly ISeriesService _seriesService;
        private readonly IMetadataResponseCache _cache;
        private readonly Logger _logger;

        public TpdbSiteBrowser(IHttpClient httpClient,
                               IConfigService configService,
                               ISeriesService seriesService,
                               IMetadataResponseCache cache,
                               Logger logger)
        {
            _httpClient = httpClient;
            _configService = configService;
            _seriesService = seriesService;
            _cache = cache;
            _logger = logger;
        }

        public SiteBrowsePage Browse(string term, int page, int pageSize)
        {
            var apiKey = _configService.TpdbApiKey;

            if (apiKey.IsNullOrWhiteSpace())
            {
                throw new TpdbApiKeyMissingException();
            }

            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
            term = term?.Trim() ?? string.Empty;

            // Cached so paging back and forth is instant, the lifetime is set under Settings > Metadata Source.
            var cacheKey = $"{term}|{page}|{pageSize}";
            var result = _cache.Get("tpdb-sites", cacheKey, () => Fetch(apiKey, term, page, pageSize));

            var libraryIds = _seriesService.AllSeriesTvdbIds().ToHashSet();

            return new SiteBrowsePage
            {
                Page = result.Page,
                PageSize = result.PageSize,
                TotalPages = result.TotalPages,
                TotalRecords = result.TotalRecords,
                Records = result.Records.Select(r => new SiteBrowseItem
                {
                    TpdbId = r.TpdbId,
                    Title = r.Title,
                    ShortName = r.ShortName,
                    Network = r.Network,
                    Url = r.Url,
                    Logo = r.Logo,
                    Poster = r.Poster,
                    Favicon = r.Favicon,
                    InLibrary = libraryIds.Contains(r.TpdbId)
                }).ToList()
            };
        }

        public bool HasApiKey => _configService.TpdbApiKey.IsNotNullOrWhiteSpace();

        public SiteBrowsePage FetchListPage(int page, int pageSize)
        {
            var apiKey = _configService.TpdbApiKey;

            if (apiKey.IsNullOrWhiteSpace())
            {
                throw new TpdbApiKeyMissingException();
            }

            return Fetch(apiKey, string.Empty, Math.Max(1, page), Math.Clamp(pageSize, 1, MaxPageSize));
        }

        private SiteBrowsePage Fetch(string apiKey, string term, int page, int pageSize)
        {
            var builder = new HttpRequestBuilder(BaseUrl)
                .Resource("sites")
                .Accept(HttpAccept.Json)
                .AddQueryParam("page", page)
                .AddQueryParam("per_page", pageSize);

            if (term.IsNotNullOrWhiteSpace())
            {
                builder.AddQueryParam("q", SiteSearchNormalizer.Clean(term));
            }

            var request = builder.Build();
            request.Headers.Add("Authorization", $"Bearer {apiKey}");
            request.SuppressHttpError = true;

            var response = _httpClient.Get(request);

            if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, "ThePornDB rejected the API key. Check it under Settings > Metadata Source.");
            }

            if (response.HasHttpError)
            {
                _logger.Warn("ThePornDB site browse failed with status {0}", response.StatusCode);
                throw new HttpException(request, response);
            }

            return Parse(response.Content, page, pageSize);
        }

        public static SiteBrowsePage Parse(string json, int page, int pageSize)
        {
            var root = JObject.Parse(json);
            var data = root["data"] as JArray ?? new JArray();
            var meta = root["meta"] as JObject;

            var result = new SiteBrowsePage
            {
                Page = meta?.Value<int?>("current_page") ?? page,
                PageSize = meta?.Value<int?>("per_page") ?? pageSize,
                TotalRecords = meta?.Value<int?>("total") ?? data.Count
            };

            result.TotalPages = meta?.Value<int?>("last_page") ??
                                (result.PageSize > 0 ? (int)Math.Ceiling(result.TotalRecords / (double)result.PageSize) : 1);

            foreach (var item in data.OfType<JObject>())
            {
                var id = item.Value<int?>("id");
                var name = item.Value<string>("name");

                if (!id.HasValue || name.IsNullOrWhiteSpace())
                {
                    continue;
                }

                result.Records.Add(new SiteBrowseItem
                {
                    TpdbId = id.Value,
                    Title = name,
                    ShortName = item.Value<string>("short_name"),
                    Network = (item["network"] as JObject)?.Value<string>("name"),
                    Url = item.Value<string>("url"),
                    Logo = item.Value<string>("logo"),
                    Poster = item.Value<string>("poster"),
                    Favicon = item.Value<string>("favicon")
                });
            }

            return result;
        }
    }
}

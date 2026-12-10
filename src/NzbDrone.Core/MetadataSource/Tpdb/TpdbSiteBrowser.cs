using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MetadataSource.Tpdb
{
    public interface IBrowseSites
    {
        SiteBrowsePage Browse(string term, int page, int pageSize);
    }

    public class SiteBrowsePage
    {
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int TotalRecords { get; set; }
        public int TotalPages { get; set; }
        public List<SiteBrowseItem> Records { get; set; } = new List<SiteBrowseItem>();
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
        private readonly ICached<SiteBrowsePage> _cache;
        private readonly Logger _logger;

        public TpdbSiteBrowser(IHttpClient httpClient,
                               IConfigService configService,
                               ISeriesService seriesService,
                               ICacheManager cacheManager,
                               Logger logger)
        {
            _httpClient = httpClient;
            _configService = configService;
            _seriesService = seriesService;
            _cache = cacheManager.GetCache<SiteBrowsePage>(GetType());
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

            // Short cache so paging back and forth is instant, while the list still stays current.
            var cacheKey = $"{term.ToLowerInvariant()}|{page}|{pageSize}";
            var result = _cache.Get(cacheKey, () => Fetch(apiKey, term, page, pageSize), TimeSpan.FromMinutes(10));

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

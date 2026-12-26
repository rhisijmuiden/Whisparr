using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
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

    /// <summary>
    /// Pages through the live site list of ThePornDB so users can browse every available site
    /// instead of having to guess the exact name for the lookup.
    /// </summary>
    public class TpdbSiteBrowser : IBrowseSites
    {
        private const int MaxPageSize = 100;

        private readonly ITpdbApiClient _client;
        private readonly IConfigService _configService;
        private readonly ISeriesService _seriesService;
        private readonly IMetadataResponseCache _cache;

        public TpdbSiteBrowser(ITpdbApiClient client,
                               IConfigService configService,
                               ISeriesService seriesService,
                               IMetadataResponseCache cache)
        {
            _client = client;
            _configService = configService;
            _seriesService = seriesService;
            _cache = cache;
        }

        public SiteBrowsePage Browse(string term, int page, int pageSize)
        {
            if (!HasApiKey)
            {
                throw new TpdbApiKeyMissingException();
            }

            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
            term = term?.Trim() ?? string.Empty;

            // Cached so paging back and forth is instant, the lifetime is set under Settings > Metadata Source.
            var cacheKey = $"{term}|{page}|{pageSize}";
            var result = _cache.Get("tpdb-sites", cacheKey, () => Fetch(term, page, pageSize));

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
            return Fetch(string.Empty, Math.Max(1, page), Math.Clamp(pageSize, 1, MaxPageSize));
        }

        private SiteBrowsePage Fetch(string term, int page, int pageSize)
        {
            var query = new Dictionary<string, string>();

            if (term.IsNotNullOrWhiteSpace())
            {
                query["q"] = SiteSearchNormalizer.Clean(term);
            }

            var result = _client.GetPage("sites", query, page, pageSize);

            return new SiteBrowsePage
            {
                Page = result.CurrentPage,
                PageSize = result.PerPage,
                TotalRecords = result.Total,
                TotalPages = result.LastPage,
                Records = result.Data.Select(MapItem).Where(i => i != null).ToList()
            };
        }

        private static SiteBrowseItem MapItem(JObject item)
        {
            var id = TpdbJson.ToInt(item["id"]);
            var name = TpdbJson.ToText(item["name"]);

            if (!id.HasValue || name == null)
            {
                return null;
            }

            return new SiteBrowseItem
            {
                TpdbId = id.Value,
                Title = name,
                ShortName = TpdbJson.ToText(item["short_name"]),
                Network = TpdbJson.ToText((item["network"] as JObject)?["name"]),
                Url = TpdbJson.ToText(item["url"]),
                Logo = TpdbJson.ToText(item["logo"]),
                Poster = TpdbJson.ToText(item["poster"]),
                Favicon = TpdbJson.ToText(item["favicon"])
            };
        }
    }
}

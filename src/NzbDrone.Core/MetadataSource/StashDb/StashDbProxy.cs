using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MetadataSource.Cache;

namespace NzbDrone.Core.MetadataSource.StashDb
{
    public interface IStashDbProxy
    {
        bool IsConfigured { get; }
        List<StashDbScene> FindByOsHash(string osHash);
        List<StashDbScene> SearchScenes(string term, int limit = 10);
        void Test(string url, string apiKey);
    }

    public class StashDbScene
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Date { get; set; }
        public string Code { get; set; }
        public int? Duration { get; set; }
        public string Studio { get; set; }
        public string ParentStudio { get; set; }
        public List<string> Performers { get; set; } = new List<string>();
        public string Url => Id.IsNullOrWhiteSpace() ? null : $"https://stashdb.org/scenes/{Id}";
    }

    public class StashDbException : Exception
    {
        public StashDbException(string message, Exception inner = null)
            : base(message, inner)
        {
        }
    }

    /// <summary>
    /// Small client for the StashDB (stash-box) GraphQL API. Used as a second opinion next to ThePornDB:
    /// a file can be identified by its OpenSubtitles hash even when its name says nothing useful.
    /// </summary>
    public class StashDbProxy : IStashDbProxy
    {
        private const string SceneFields = "id title release_date date code duration studio { name parent { name } } performers { as performer { name } }";

        private const string FingerprintQuery = "query($fp: [[FingerprintQueryInput!]!]!) { findScenesBySceneFingerprints(fingerprints: $fp) { " + SceneFields + " } }";
        private const string SearchQuery = "query($term: String!, $limit: Int) { searchScene(term: $term, limit: $limit) { " + SceneFields + " } }";
        private const string TestQuery = "query { me { name } }";

        private readonly IHttpClient _httpClient;
        private readonly IConfigService _configService;
        private readonly IMetadataResponseCache _cache;
        private readonly Logger _logger;

        public StashDbProxy(IHttpClient httpClient, IConfigService configService, IMetadataResponseCache cache, Logger logger)
        {
            _httpClient = httpClient;
            _configService = configService;
            _cache = cache;
            _logger = logger;
        }

        public bool IsConfigured => _configService.StashDbApiKey.IsNotNullOrWhiteSpace();

        public List<StashDbScene> FindByOsHash(string osHash)
        {
            if (!IsConfigured || osHash.IsNullOrWhiteSpace())
            {
                return new List<StashDbScene>();
            }

            return _cache.Get("stashdb-hash", osHash, () =>
            {
                var variables = new
                {
                    fp = new[] { new[] { new { hash = osHash, algorithm = "OSHASH" } } }
                };

                var data = Execute(_configService.StashDbUrl, _configService.StashDbApiKey, FingerprintQuery, variables);

                // One list of matches per fingerprint group, we send a single group.
                var groups = data?["findScenesBySceneFingerprints"] as JArray;

                return (groups?.FirstOrDefault() as JArray ?? new JArray()).OfType<JObject>().Select(Map).ToList();
            });
        }

        public List<StashDbScene> SearchScenes(string term, int limit = 10)
        {
            if (!IsConfigured || term.IsNullOrWhiteSpace())
            {
                return new List<StashDbScene>();
            }

            limit = Math.Clamp(limit, 1, 25);

            return _cache.Get("stashdb-search", $"{term}|{limit}", () =>
            {
                var data = Execute(_configService.StashDbUrl, _configService.StashDbApiKey, SearchQuery, new { term = term.Trim(), limit });

                return (data?["searchScene"] as JArray ?? new JArray()).OfType<JObject>().Select(Map).ToList();
            });
        }

        public void Test(string url, string apiKey)
        {
            if (apiKey.IsNullOrWhiteSpace())
            {
                throw new StashDbException("Enter a StashDB API key first.");
            }

            Execute(url.IsNullOrWhiteSpace() ? _configService.StashDbUrl : url, apiKey, TestQuery, null);
        }

        private JObject Execute(string url, string apiKey, string query, object variables)
        {
            if (!IsAllowedUrl(url, out var uri))
            {
                throw new StashDbException("The StashDB URL must use https (plain http only for a local stash-box).");
            }

            var request = new HttpRequestBuilder(uri.ToString())
                .Post()
                .Accept(HttpAccept.Json)
                .SetHeader("ApiKey", apiKey)
                .Build();

            request.Headers.ContentType = "application/json";
            request.SetContent(JsonConvert.SerializeObject(new { query, variables }));
            request.SuppressHttpError = true;
            request.AllowAutoRedirect = false;
            request.RequestTimeout = TimeSpan.FromSeconds(20);

            HttpResponse response;

            try
            {
                response = _httpClient.Execute(request);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Unable to reach StashDB");
                throw new StashDbException("Unable to reach StashDB: " + ex.Message, ex);
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
            {
                throw new StashDbException("StashDB rejected the API key.");
            }

            if (response.HasHttpError)
            {
                throw new StashDbException($"StashDB answered with status {(int)response.StatusCode}.");
            }

            JObject root;

            try
            {
                root = JObject.Parse(response.Content);
            }
            catch (JsonException ex)
            {
                throw new StashDbException("StashDB sent an answer that is not valid JSON.", ex);
            }

            if (root["errors"] is JArray errors && errors.Count > 0)
            {
                var message = errors[0]?.Value<string>("message") ?? "unknown error";

                if (message.Contains("not authorized", StringComparison.OrdinalIgnoreCase) || message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase))
                {
                    throw new StashDbException("StashDB rejected the API key.");
                }

                throw new StashDbException("StashDB error: " + message);
            }

            return root["data"] as JObject;
        }

        public static bool IsAllowedUrl(string url, out Uri uri)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                return false;
            }

            if (uri.Scheme == Uri.UriSchemeHttps)
            {
                return true;
            }

            if (uri.Scheme != Uri.UriSchemeHttp)
            {
                return false;
            }

            // The API key travels in a header, so plain http is only fine on the local network.
            if (uri.IsLoopback || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || !uri.Host.Contains('.'))
            {
                return true;
            }

            return System.Net.IPAddress.TryParse(uri.Host, out var ip) && IsPrivate(ip);
        }

        private static bool IsPrivate(System.Net.IPAddress ip)
        {
            if (System.Net.IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal)
            {
                return true;
            }

            var bytes = ip.MapToIPv4().GetAddressBytes();

            return bytes[0] == 10 ||
                   (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                   (bytes[0] == 192 && bytes[1] == 168);
        }

        public static StashDbScene Map(JObject scene)
        {
            var studio = scene["studio"] as JObject;

            return new StashDbScene
            {
                Id = scene.Value<string>("id"),
                Title = scene.Value<string>("title"),
                Date = scene.Value<string>("release_date") ?? scene.Value<string>("date"),
                Code = scene.Value<string>("code"),
                Duration = scene.Value<int?>("duration"),
                Studio = studio?.Value<string>("name"),
                ParentStudio = (studio?["parent"] as JObject)?.Value<string>("name"),
                Performers = (scene["performers"] as JArray ?? new JArray())
                    .OfType<JObject>()
                    .Select(p => p.Value<string>("as").IsNotNullOrWhiteSpace() ? p.Value<string>("as") : (p["performer"] as JObject)?.Value<string>("name"))
                    .Where(n => n.IsNotNullOrWhiteSpace())
                    .ToList()
            };
        }
    }
}

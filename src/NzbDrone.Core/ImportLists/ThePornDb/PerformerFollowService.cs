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
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.MetadataSource.Cache;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.ImportLists.TPDb
{
    public interface IPerformerFollowService
    {
        List<PerformerSearchResult> Search(string term);
        List<FollowedPerformer> GetFollowed();
        FollowedPerformer Follow(FollowPerformerRequest request);
        void Unfollow(int id);
        void SyncNow(int? id);
    }

    public class PerformerSearchResult
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Image { get; set; }
        public string Disambiguation { get; set; }
        public int? SceneCount { get; set; }
        public int? FollowId { get; set; }
    }

    public class FollowedPerformer
    {
        public int Id { get; set; }
        public string PerformerId { get; set; }
        public string Name { get; set; }
        public string Image { get; set; }
        public bool Enabled { get; set; }
        public bool SearchForMissingEpisodes { get; set; }
        public string RootFolderPath { get; set; }
        public int QualityProfileId { get; set; }
        public HashSet<int> Tags { get; set; }
        public DateTime? LastSync { get; set; }
        public bool HasFailures { get; set; }
    }

    public class FollowPerformerRequest
    {
        public string PerformerId { get; set; }
        public string Name { get; set; }
        public string Image { get; set; }
        public string RootFolderPath { get; set; }
        public int QualityProfileId { get; set; }
        public bool SearchForMissingEpisodes { get; set; }
        public HashSet<int> Tags { get; set; }
    }

    /// <summary>
    /// "Follow" a performer: stored as a ThePornDB performer import list that adds the site and monitors
    /// only that performer's scenes, so new scenes are picked up by the normal import list sync.
    /// </summary>
    public class PerformerFollowService : IPerformerFollowService
    {
        private const string BaseUrl = "https://api.theporndb.net";

        private readonly IImportListFactory _importListFactory;
        private readonly IImportListStatusService _importListStatusService;
        private readonly IHttpClient _httpClient;
        private readonly IConfigService _configService;
        private readonly IMetadataResponseCache _cache;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly IRootFolderService _rootFolderService;
        private readonly IQualityProfileService _qualityProfileService;
        private readonly Logger _logger;

        public PerformerFollowService(IImportListFactory importListFactory,
                                      IImportListStatusService importListStatusService,
                                      IHttpClient httpClient,
                                      IConfigService configService,
                                      IMetadataResponseCache cache,
                                      IManageCommandQueue commandQueueManager,
                                      IRootFolderService rootFolderService,
                                      IQualityProfileService qualityProfileService,
                                      Logger logger)
        {
            _importListFactory = importListFactory;
            _importListStatusService = importListStatusService;
            _httpClient = httpClient;
            _configService = configService;
            _cache = cache;
            _commandQueueManager = commandQueueManager;
            _rootFolderService = rootFolderService;
            _qualityProfileService = qualityProfileService;
            _logger = logger;
        }

        public List<PerformerSearchResult> Search(string term)
        {
            term = term?.Trim() ?? string.Empty;

            if (term.Length < 2)
            {
                return new List<PerformerSearchResult>();
            }

            var apiKey = _configService.TpdbApiKey;

            if (apiKey.IsNullOrWhiteSpace())
            {
                throw new TpdbApiKeyMissingException();
            }

            var results = _cache.Get("tpdb-performers", term, () => FetchPerformers(apiKey, term));
            var followed = GetFollowedDefinitions()
                .GroupBy(d => ((TPDbPerformerSettings)d.Settings).PerformerId?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

            return results.Select(r => new PerformerSearchResult
            {
                Id = r.Id,
                Name = r.Name,
                Image = r.Image,
                Disambiguation = r.Disambiguation,
                SceneCount = r.SceneCount,
                FollowId = followed.TryGetValue(r.Id, out var followId) ? followId : null
            }).ToList();
        }

        public List<FollowedPerformer> GetFollowed()
        {
            var statuses = _importListStatusService.GetBlockedProviders().ToDictionary(s => s.ProviderId);

            return GetFollowedDefinitions().Select(d =>
            {
                var settings = (TPDbPerformerSettings)d.Settings;

                return new FollowedPerformer
                {
                    Id = d.Id,
                    PerformerId = settings.PerformerId,
                    Name = settings.PerformerName.IsNotNullOrWhiteSpace() ? settings.PerformerName : d.Name,
                    Image = settings.PerformerImage,
                    Enabled = d.EnableAutomaticAdd,
                    SearchForMissingEpisodes = d.SearchForMissingEpisodes,
                    RootFolderPath = d.RootFolderPath,
                    QualityProfileId = d.QualityProfileId,
                    Tags = d.Tags,
                    LastSync = _importListStatusService.GetLastSyncListInfo(d.Id),
                    HasFailures = statuses.ContainsKey(d.Id)
                };
            })
            .OrderBy(p => p.Name)
            .ToList();
        }

        public FollowedPerformer Follow(FollowPerformerRequest request)
        {
            var performerId = request.PerformerId?.Trim();

            if (performerId.IsNullOrWhiteSpace() || performerId.Length > 64 || !performerId.All(c => char.IsLetterOrDigit(c) || c == '-'))
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, "A valid ThePornDB performer id is required.");
            }

            if (request.RootFolderPath.IsNullOrWhiteSpace() || request.QualityProfileId <= 0)
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, "Choose a root folder and a quality profile.");
            }

            if (!_rootFolderService.All().Any(r => r.Path.PathEquals(request.RootFolderPath.Trim())))
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, "The root folder does not exist in Whisparr.");
            }

            if (!_qualityProfileService.Exists(request.QualityProfileId))
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, "The quality profile does not exist.");
            }

            var existing = GetFollowedDefinitions().FirstOrDefault(d => string.Equals(((TPDbPerformerSettings)d.Settings).PerformerId?.Trim(), performerId, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                return GetFollowed().First(f => f.Id == existing.Id);
            }

            var name = request.Name.IsNotNullOrWhiteSpace() ? request.Name.Trim() : $"Performer {performerId}";

            var definition = new ImportListDefinition
            {
                Name = name.Length > 90 ? $"Follow: {name.Substring(0, 90)}" : $"Follow: {name}",
                Implementation = nameof(TPDbPerformer),
                ConfigContract = nameof(TPDbPerformerSettings),
                EnableAutomaticAdd = true,
                SearchForMissingEpisodes = request.SearchForMissingEpisodes,
                ShouldMonitor = ImportListMonitorTypes.SpecificEpisode,
                SiteMonitorType = MonitorTypes.None,
                MonitorNewItems = NewItemMonitorTypes.None,
                RootFolderPath = request.RootFolderPath.Trim(),
                QualityProfileId = request.QualityProfileId,
                Tags = request.Tags ?? new HashSet<int>(),
                Settings = new TPDbPerformerSettings
                {
                    PerformerId = performerId,
                    PerformerName = name,
                    PerformerImage = IsHttpUrl(request.Image) ? request.Image : null
                }
            };

            var validation = definition.Settings.Validate();

            if (!validation.IsValid)
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, string.Join(", ", validation.Errors.Select(e => e.ErrorMessage)));
            }

            definition = _importListFactory.Create(definition);

            _logger.Info("Now following performer {0} ({1})", name, performerId);

            // Pull the performer's scenes straight away instead of waiting for the next scheduled sync.
            _commandQueueManager.Push(new ImportListSyncCommand(definition.Id));

            return GetFollowed().First(f => f.Id == definition.Id);
        }

        public void Unfollow(int id)
        {
            var definition = _importListFactory.Find(id);

            if (definition == null || definition.Implementation != nameof(TPDbPerformer))
            {
                throw new NzbDroneClientException(HttpStatusCode.NotFound, "Followed performer not found.");
            }

            _importListFactory.Delete(id);
        }

        public void SyncNow(int? id)
        {
            if (id.HasValue)
            {
                if (GetFollowedDefinitions().All(d => d.Id != id.Value))
                {
                    throw new NzbDroneClientException(HttpStatusCode.NotFound, "Followed performer not found.");
                }

                _commandQueueManager.Push(new ImportListSyncCommand(id.Value));
                return;
            }

            foreach (var definition in GetFollowedDefinitions().Where(d => d.EnableAutomaticAdd))
            {
                _commandQueueManager.Push(new ImportListSyncCommand(definition.Id));
            }
        }

        private List<ImportListDefinition> GetFollowedDefinitions()
        {
            return _importListFactory.All()
                                     .Where(d => d.Implementation == nameof(TPDbPerformer) && d.Settings is TPDbPerformerSettings)
                                     .ToList();
        }

        private List<PerformerSearchResult> FetchPerformers(string apiKey, string term)
        {
            var request = new HttpRequestBuilder(BaseUrl)
                .Resource("performers")
                .Accept(HttpAccept.Json)
                .AddQueryParam("q", term)
                .AddQueryParam("per_page", 30)
                .Build();

            request.Headers.Add("Authorization", $"Bearer {apiKey}");
            request.SuppressHttpError = true;

            var response = _httpClient.Get(request);

            if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, "ThePornDB rejected the API key. Check it under Settings > Metadata Source.");
            }

            if (response.HasHttpError)
            {
                _logger.Warn("ThePornDB performer search failed with status {0}", response.StatusCode);
                throw new HttpException(request, response);
            }

            return ParsePerformers(response.Content);
        }

        public static List<PerformerSearchResult> ParsePerformers(string json)
        {
            var root = JObject.Parse(json);
            var data = root["data"] as JArray ?? new JArray();
            var results = new List<PerformerSearchResult>();

            foreach (var item in data.OfType<JObject>())
            {
                var id = item.Value<string>("id") ?? item.Value<string>("_id");
                var name = item.Value<string>("name");

                if (id.IsNullOrWhiteSpace() || name.IsNullOrWhiteSpace())
                {
                    continue;
                }

                var image = new[] { "face", "thumbnail", "image" }
                    .Select(k => item.Value<string>(k))
                    .FirstOrDefault(IsHttpUrl);

                results.Add(new PerformerSearchResult
                {
                    Id = id,
                    Name = name,
                    Image = image,
                    Disambiguation = item.Value<string>("disambiguation"),
                    SceneCount = (item["extras"] as JObject)?.Value<int?>("scene_count") ?? item.Value<int?>("scene_count")
                });
            }

            return results;
        }

        private static bool IsHttpUrl(string value)
        {
            return value.IsNotNullOrWhiteSpace() &&
                   Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
                   (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        }
    }
}

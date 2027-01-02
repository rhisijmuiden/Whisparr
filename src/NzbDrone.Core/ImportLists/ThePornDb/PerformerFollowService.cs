using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.MetadataSource.Cache;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Performers;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.SeriesStats;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Events;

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

        // The folder in the library, empty as long as it is not made yet
        public int? SeriesId { get; set; }
        public string TitleSlug { get; set; }
        public string Path { get; set; }
        public int SceneCount { get; set; }
        public int SceneFileCount { get; set; }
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
    /// "Follow" a performer: stored as a ThePornDB performer import list. All scenes go in one folder with the name
    /// of the performer, which the library treats like a site.
    /// </summary>
    public class PerformerFollowService : IPerformerFollowService, IHandle<SeriesDeletedEvent>
    {
        private const int MaxSearchResults = 30;

        private readonly IImportListFactory _importListFactory;
        private readonly IImportListStatusService _importListStatusService;
        private readonly ITpdbApiClient _client;
        private readonly IConfigService _configService;
        private readonly IMetadataResponseCache _cache;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly IRootFolderService _rootFolderService;
        private readonly IQualityProfileService _qualityProfileService;
        private readonly IPerformerFolderService _performerFolderService;
        private readonly ISeriesStatisticsService _seriesStatisticsService;
        private readonly Logger _logger;

        public PerformerFollowService(IImportListFactory importListFactory,
                                      IImportListStatusService importListStatusService,
                                      ITpdbApiClient client,
                                      IConfigService configService,
                                      IMetadataResponseCache cache,
                                      IManageCommandQueue commandQueueManager,
                                      IRootFolderService rootFolderService,
                                      IQualityProfileService qualityProfileService,
                                      IPerformerFolderService performerFolderService,
                                      ISeriesStatisticsService seriesStatisticsService,
                                      Logger logger)
        {
            _importListFactory = importListFactory;
            _importListStatusService = importListStatusService;
            _client = client;
            _configService = configService;
            _cache = cache;
            _commandQueueManager = commandQueueManager;
            _rootFolderService = rootFolderService;
            _qualityProfileService = qualityProfileService;
            _performerFolderService = performerFolderService;
            _seriesStatisticsService = seriesStatisticsService;
            _logger = logger;
        }

        public List<PerformerSearchResult> Search(string term)
        {
            term = term?.Trim() ?? string.Empty;

            if (term.Length < 2)
            {
                return new List<PerformerSearchResult>();
            }

            if (_configService.TpdbApiKey.IsNullOrWhiteSpace())
            {
                throw new TpdbApiKeyMissingException();
            }

            var results = _cache.Get("tpdb-performers", term, () => FetchPerformers(term));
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
                var folder = settings.OwnFolder ? _performerFolderService.Find(settings.PerformerId) : null;
                var statistics = folder == null ? null : _seriesStatisticsService.SeriesStatistics(folder.Id, folder.QualityProfileId);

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
                    LastSync = settings.OwnFolder ? folder?.LastInfoSync : _importListStatusService.GetLastSyncListInfo(d.Id),
                    HasFailures = statuses.ContainsKey(d.Id),
                    SeriesId = folder?.Id,
                    TitleSlug = folder?.TitleSlug,
                    Path = folder?.Path,
                    SceneCount = statistics?.TotalEpisodeCount ?? 0,
                    SceneFileCount = statistics?.EpisodeFileCount ?? 0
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
                    PerformerImage = IsHttpUrl(request.Image) ? request.Image : null,
                    OwnFolder = true
                }
            };

            var validation = definition.Settings.Validate();

            if (!validation.IsValid)
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, string.Join(", ", validation.Errors.Select(e => e.ErrorMessage)));
            }

            definition = _importListFactory.Create(definition);

            _logger.Info("Now following performer {0} ({1})", name, performerId);

            // Make the folder and get the scenes straight away instead of waiting for the next scheduled sync.
            _performerFolderService.Resume(definition);

            return GetFollowed().First(f => f.Id == definition.Id);
        }

        public void Unfollow(int id)
        {
            var definition = _importListFactory.Find(id);

            if (definition == null || definition.Implementation != nameof(TPDbPerformer))
            {
                throw new NzbDroneClientException(HttpStatusCode.NotFound, "Followed performer not found.");
            }

            var settings = definition.Settings as TPDbPerformerSettings;

            _importListFactory.Delete(id);

            if (settings is { OwnFolder: true })
            {
                _performerFolderService.Release(settings.PerformerId);
            }
        }

        public void Handle(SeriesDeletedEvent message)
        {
            // Otherwise the next sync would bring the deleted folder back
            var performerIds = message.Series.Where(s => s.IsPerformer).Select(s => s.PerformerId).ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (performerIds.Empty())
            {
                return;
            }

            foreach (var definition in GetFollowedDefinitions())
            {
                if (definition.Settings is TPDbPerformerSettings { OwnFolder: true } settings && performerIds.Contains(settings.PerformerId?.Trim() ?? string.Empty))
                {
                    _logger.Info("The folder of {0} was deleted, no longer following", settings.PerformerName ?? definition.Name);
                    _importListFactory.Delete(definition.Id);
                }
            }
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

        private List<PerformerSearchResult> FetchPerformers(string term)
        {
            return ParsePerformers(_client.GetPage("performers", new Dictionary<string, string> { ["q"] = term }, 1, MaxSearchResults).Data);
        }

        public static List<PerformerSearchResult> ParsePerformers(IEnumerable<JObject> data)
        {
            var results = new List<PerformerSearchResult>();

            foreach (var item in data)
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

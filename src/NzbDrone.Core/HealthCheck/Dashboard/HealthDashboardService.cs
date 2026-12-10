using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.DiskSpace;
using NzbDrone.Core.Download;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.MediaFiles.WatchFolders;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.ThingiProvider.Status;

namespace NzbDrone.Core.HealthCheck.Dashboard
{
    public interface IHealthDashboardService
    {
        HealthDashboard Get();
    }

    public enum DashboardState
    {
        Ok,
        Warning,
        Error,
        Disabled
    }

    public class HealthDashboard
    {
        public DateTime GeneratedAt { get; set; }
        public DashboardState Overall { get; set; }
        public List<FolderHealth> Folders { get; set; } = new List<FolderHealth>();
        public List<DiskHealth> Disks { get; set; } = new List<DiskHealth>();
        public List<ProviderHealth> Indexers { get; set; } = new List<ProviderHealth>();
        public List<ProviderHealth> DownloadClients { get; set; } = new List<ProviderHealth>();
        public List<HealthCheck> Checks { get; set; } = new List<HealthCheck>();
        public AutoImportHealth AutoImport { get; set; } = new AutoImportHealth();
    }

    public class AutoImportHealth
    {
        public int Folders { get; set; }
        public int Imported { get; set; }
        public int Waiting { get; set; }
        public int NoMatch { get; set; }
        public int Rejected { get; set; }
        public int Failed { get; set; }
        public DashboardState State { get; set; }
        public List<WatchFolderItem> RecentProblems { get; set; } = new List<WatchFolderItem>();
    }

    public class FolderHealth
    {
        public string Path { get; set; }
        public string Kind { get; set; }
        public bool Exists { get; set; }
        public bool Readable { get; set; }
        public bool Writable { get; set; }
        public long? FreeSpace { get; set; }
        public long? TotalSpace { get; set; }
        public DashboardState State { get; set; }
        public string Message { get; set; }
    }

    public class DiskHealth
    {
        public string Path { get; set; }
        public string Label { get; set; }
        public long FreeSpace { get; set; }
        public long TotalSpace { get; set; }
        public double UsedPercent { get; set; }
        public DashboardState State { get; set; }
    }

    public class ProviderHealth
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Implementation { get; set; }
        public string Protocol { get; set; }
        public bool Enabled { get; set; }
        public List<string> Features { get; set; } = new List<string>();
        public DateTime? MostRecentFailure { get; set; }
        public DateTime? DisabledTill { get; set; }
        public int EscalationLevel { get; set; }
        public DashboardState State { get; set; }
    }

    /// <summary>
    /// One overview of everything that silently breaks downloads: folder permissions, free space,
    /// indexers and download clients, plus the regular health checks.
    /// </summary>
    public class HealthDashboardService : IHealthDashboardService
    {
        private const double DiskWarningPercent = 90;
        private const double DiskErrorPercent = 97;

        private readonly IRootFolderService _rootFolderService;
        private readonly IDiskSpaceService _diskSpaceService;
        private readonly IDiskProvider _diskProvider;
        private readonly IAppFolderInfo _appFolderInfo;
        private readonly IConfigService _configService;
        private readonly IIndexerFactory _indexerFactory;
        private readonly IIndexerStatusRepository _indexerStatusRepository;
        private readonly IDownloadClientFactory _downloadClientFactory;
        private readonly IDownloadClientStatusRepository _downloadClientStatusRepository;
        private readonly IHealthCheckService _healthCheckService;
        private readonly IWatchFolderService _watchFolderService;
        private readonly IWatchFolderItemRepository _watchFolderItemRepository;
        private readonly Logger _logger;

        public HealthDashboardService(IRootFolderService rootFolderService,
                                      IDiskSpaceService diskSpaceService,
                                      IDiskProvider diskProvider,
                                      IAppFolderInfo appFolderInfo,
                                      IConfigService configService,
                                      IIndexerFactory indexerFactory,
                                      IIndexerStatusRepository indexerStatusRepository,
                                      IDownloadClientFactory downloadClientFactory,
                                      IDownloadClientStatusRepository downloadClientStatusRepository,
                                      IHealthCheckService healthCheckService,
                                      IWatchFolderService watchFolderService,
                                      IWatchFolderItemRepository watchFolderItemRepository,
                                      Logger logger)
        {
            _rootFolderService = rootFolderService;
            _diskSpaceService = diskSpaceService;
            _diskProvider = diskProvider;
            _appFolderInfo = appFolderInfo;
            _configService = configService;
            _indexerFactory = indexerFactory;
            _indexerStatusRepository = indexerStatusRepository;
            _downloadClientFactory = downloadClientFactory;
            _downloadClientStatusRepository = downloadClientStatusRepository;
            _healthCheckService = healthCheckService;
            _watchFolderService = watchFolderService;
            _watchFolderItemRepository = watchFolderItemRepository;
            _logger = logger;
        }

        public HealthDashboard Get()
        {
            var dashboard = new HealthDashboard
            {
                GeneratedAt = DateTime.UtcNow
            };

            var minimumFreeBytes = Math.Max(0, _configService.MinimumFreeSpaceWhenImporting) * 1024L * 1024L;

            foreach (var rootFolder in _rootFolderService.All())
            {
                dashboard.Folders.Add(CheckFolder(rootFolder.Path, "RootFolder", minimumFreeBytes));
            }

            dashboard.Folders.Add(CheckFolder(_appFolderInfo.AppDataFolder, "AppData", 0));

            if (_configService.RecycleBin.IsNotNullOrWhiteSpace())
            {
                dashboard.Folders.Add(CheckFolder(_configService.RecycleBin, "RecycleBin", 0));
            }

            var watchFolders = SafeGet(() => _watchFolderService.All().Where(w => w.Enabled).ToList(), "watch folders");

            foreach (var watchFolder in watchFolders)
            {
                dashboard.Folders.Add(CheckWatchFolder(watchFolder));
            }

            dashboard.AutoImport = BuildAutoImport(watchFolders);

            dashboard.Disks = SafeGet(() => _diskSpaceService.GetFreeSpace(), "disk space")
                .Select(d =>
                {
                    var used = d.TotalSpace > 0 ? Math.Round((d.TotalSpace - d.FreeSpace) * 100.0 / d.TotalSpace, 1) : 0;

                    return new DiskHealth
                    {
                        Path = d.Path,
                        Label = d.Label,
                        FreeSpace = d.FreeSpace,
                        TotalSpace = d.TotalSpace,
                        UsedPercent = used,
                        State = used >= DiskErrorPercent ? DashboardState.Error : used >= DiskWarningPercent ? DashboardState.Warning : DashboardState.Ok
                    };
                })
                .ToList();

            var indexerStatuses = SafeGet(() => _indexerStatusRepository.All().ToList(), "indexer status").ToDictionary(s => s.ProviderId);

            dashboard.Indexers = SafeGet(() => _indexerFactory.All(), "indexers").Select(i =>
            {
                var features = new List<string>();

                if (i.EnableRss)
                {
                    features.Add("Rss");
                }

                if (i.EnableAutomaticSearch)
                {
                    features.Add("AutomaticSearch");
                }

                if (i.EnableInteractiveSearch)
                {
                    features.Add("InteractiveSearch");
                }

                return BuildProvider(i.Id, i.Name, i.Implementation, i.Protocol.ToString(), i.Enable, features, indexerStatuses.GetValueOrDefault(i.Id));
            })
            .OrderBy(p => p.State == DashboardState.Disabled)
            .ThenBy(p => p.Name)
            .ToList();

            var clientStatuses = SafeGet(() => _downloadClientStatusRepository.All().ToList(), "download client status").ToDictionary(s => s.ProviderId);

            dashboard.DownloadClients = SafeGet(() => _downloadClientFactory.All(), "download clients")
                .Select(c => BuildProvider(c.Id, c.Name, c.Implementation, c.Protocol.ToString(), c.Enable, new List<string>(), clientStatuses.GetValueOrDefault(c.Id)))
                .OrderBy(p => p.State == DashboardState.Disabled)
                .ThenBy(p => p.Name)
                .ToList();

            dashboard.Checks = SafeGet(() => _healthCheckService.Results(), "health checks");

            var states = dashboard.Folders.Select(f => f.State)
                .Concat(dashboard.Disks.Select(d => d.State))
                .Concat(dashboard.Indexers.Select(i => i.State))
                .Concat(dashboard.DownloadClients.Select(c => c.State))
                .Append(dashboard.AutoImport.State)
                .Concat(dashboard.Checks.Select(c => c.Type == HealthCheckResult.Error ? DashboardState.Error : c.Type == HealthCheckResult.Warning ? DashboardState.Warning : DashboardState.Ok))
                .ToList();

            dashboard.Overall = states.Contains(DashboardState.Error) ? DashboardState.Error :
                                states.Contains(DashboardState.Warning) ? DashboardState.Warning :
                                DashboardState.Ok;

            if (!dashboard.Indexers.Any(i => i.Enabled))
            {
                dashboard.Overall = DashboardState.Error;
            }

            return dashboard;
        }

        private FolderHealth CheckWatchFolder(WatchFolder watchFolder)
        {
            var health = new FolderHealth { Path = watchFolder.Path, Kind = "WatchFolder" };

            try
            {
                var access = _watchFolderService.CheckAccess(watchFolder);
                health.Exists = access.Exists;
                health.Readable = access.Readable;
                health.Writable = access.Writable;

                if (access.Exists)
                {
                    health.FreeSpace = _diskProvider.GetAvailableSpace(watchFolder.Path);
                    health.TotalSpace = _diskProvider.GetTotalSize(watchFolder.Path);
                }

                var problem = access.Problem ?? watchFolder.LastScanError;
                health.Message = problem;
                health.State = access.Problem != null ? DashboardState.Error :
                               watchFolder.LastScanError != null ? DashboardState.Warning :
                               DashboardState.Ok;
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Health dashboard check failed for watch folder '{0}'", watchFolder.Path);
                health.State = DashboardState.Error;
                health.Message = "FolderCheckFailed";
            }

            return health;
        }

        private AutoImportHealth BuildAutoImport(List<WatchFolder> watchFolders)
        {
            var health = new AutoImportHealth { Folders = watchFolders.Count, State = DashboardState.Ok };

            if (!watchFolders.Any())
            {
                health.State = DashboardState.Disabled;
                return health;
            }

            var ids = watchFolders.Select(w => w.Id).ToHashSet();
            var items = SafeGet(() => _watchFolderItemRepository.All().Where(i => ids.Contains(i.WatchFolderId)).ToList(), "watch folder items");

            health.Imported = items.Count(i => i.Status == WatchFolderItemStatus.Imported);
            health.Waiting = items.Count(i => i.Status == WatchFolderItemStatus.Waiting);
            health.NoMatch = items.Count(i => i.Status == WatchFolderItemStatus.NoMatch);
            health.Rejected = items.Count(i => i.Status == WatchFolderItemStatus.Rejected);
            health.Failed = items.Count(i => i.Status == WatchFolderItemStatus.Failed);
            health.RecentProblems = items.Where(i => i.Status == WatchFolderItemStatus.Failed ||
                                                     i.Status == WatchFolderItemStatus.NoMatch ||
                                                     i.Status == WatchFolderItemStatus.Rejected)
                                         .OrderByDescending(i => i.Status == WatchFolderItemStatus.Failed)
                                         .ThenByDescending(i => i.LastAttempt)
                                         .Take(8)
                                         .ToList();

            // Unmatched files are normal in a collection, failures (permissions, disk) are not
            health.State = health.Failed > 0 ? DashboardState.Error :
                           health.NoMatch + health.Rejected > 0 ? DashboardState.Warning :
                           DashboardState.Ok;

            return health;
        }

        private FolderHealth CheckFolder(string path, string kind, long minimumFreeBytes)
        {
            var health = new FolderHealth { Path = path, Kind = kind };

            try
            {
                if (path.IsNullOrWhiteSpace() || !path.IsPathValid(PathValidationType.CurrentOs))
                {
                    health.State = DashboardState.Error;
                    health.Message = "InvalidPath";
                    return health;
                }

                health.Exists = _diskProvider.FolderExists(path);

                if (!health.Exists)
                {
                    health.State = DashboardState.Error;
                    health.Message = "FolderMissing";
                    return health;
                }

                try
                {
                    using var entries = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
                    entries.MoveNext();
                    health.Readable = true;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
                {
                    health.Readable = false;
                }

                // Creates and removes a tiny test file: the only reliable test on network shares and Docker volumes.
                health.Writable = _diskProvider.FolderWritable(path);
                health.FreeSpace = _diskProvider.GetAvailableSpace(path);
                health.TotalSpace = _diskProvider.GetTotalSize(path);

                if (!health.Readable || !health.Writable)
                {
                    health.State = DashboardState.Error;
                    health.Message = !health.Readable ? "FolderNotReadable" : "FolderNotWritable";
                }
                else if (minimumFreeBytes > 0 && health.FreeSpace.HasValue && health.FreeSpace.Value < minimumFreeBytes)
                {
                    health.State = DashboardState.Error;
                    health.Message = "FolderBelowMinimumFreeSpace";
                }
                else if (health.FreeSpace.HasValue && health.TotalSpace.GetValueOrDefault() > 0 &&
                         health.FreeSpace.Value * 100.0 / health.TotalSpace.Value < 100 - DiskWarningPercent)
                {
                    health.State = DashboardState.Warning;
                    health.Message = "FolderLowFreeSpace";
                }
                else
                {
                    health.State = DashboardState.Ok;
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Health dashboard check failed for '{0}'", path);
                health.State = DashboardState.Error;
                health.Message = "FolderCheckFailed";
            }

            return health;
        }

        private static ProviderHealth BuildProvider(int id, string name, string implementation, string protocol, bool enabled, List<string> features, ProviderStatusBase status)
        {
            var health = new ProviderHealth
            {
                Id = id,
                Name = name,
                Implementation = implementation,
                Protocol = protocol,
                Enabled = enabled,
                Features = features,
                MostRecentFailure = status?.MostRecentFailure,
                DisabledTill = status?.DisabledTill,
                EscalationLevel = status?.EscalationLevel ?? 0
            };

            if (!enabled)
            {
                health.State = DashboardState.Disabled;
            }
            else if (status != null && status.IsDisabled())
            {
                health.State = DashboardState.Error;
            }
            else if (status?.MostRecentFailure != null && status.MostRecentFailure.Value > DateTime.UtcNow.AddHours(-24))
            {
                health.State = DashboardState.Warning;
            }
            else
            {
                health.State = DashboardState.Ok;
            }

            return health;
        }

        private List<T> SafeGet<T>(Func<List<T>> getter, string what)
        {
            try
            {
                return getter() ?? new List<T>();
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Health dashboard could not load {0}", what);
                return new List<T>();
            }
        }
    }
}

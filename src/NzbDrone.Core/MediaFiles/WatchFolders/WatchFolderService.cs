using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    public interface IWatchFolderService
    {
        List<WatchFolder> All();
        WatchFolder Get(int id);
        WatchFolder Add(WatchFolder watchFolder);
        WatchFolder Update(WatchFolder watchFolder);
        void Delete(int id);

        /// <summary>
        /// Returns why a path can not be a watch folder (it would scan or empty the library), or null when it is fine.
        /// </summary>
        string GetPathConflict(string path, int ignoreId = 0);

        /// <summary>
        /// Same check as GetPathConflict, but also names the root folder, site or watch folder that is in the way.
        /// </summary>
        WatchFolderPathConflict FindPathConflict(string path, int ignoreId = 0);

        WatchFolderHealth CheckAccess(WatchFolder watchFolder);
    }

    public class WatchFolderHealth
    {
        public bool Exists { get; set; }
        public bool Readable { get; set; }
        public bool Writable { get; set; }

        // Null when the folder can be scanned and imported as configured
        public string Problem { get; set; }
    }

    public class WatchFolderPathConflict
    {
        public string Reason { get; set; }
        public string ConflictPath { get; set; }
        public string SiteTitle { get; set; }
    }

    public class WatchFolderService : IWatchFolderService
    {
        private readonly IWatchFolderRepository _repository;
        private readonly IWatchFolderItemRepository _itemRepository;
        private readonly IWatchFolderRuleRepository _ruleRepository;
        private readonly IRootFolderService _rootFolderService;
        private readonly ISeriesService _seriesService;
        private readonly IAppFolderInfo _appFolderInfo;
        private readonly IDiskProvider _diskProvider;

        public WatchFolderService(IWatchFolderRepository repository,
                                  IWatchFolderItemRepository itemRepository,
                                  IWatchFolderRuleRepository ruleRepository,
                                  IRootFolderService rootFolderService,
                                  ISeriesService seriesService,
                                  IAppFolderInfo appFolderInfo,
                                  IDiskProvider diskProvider)
        {
            _repository = repository;
            _itemRepository = itemRepository;
            _ruleRepository = ruleRepository;
            _rootFolderService = rootFolderService;
            _seriesService = seriesService;
            _appFolderInfo = appFolderInfo;
            _diskProvider = diskProvider;
        }

        public List<WatchFolder> All()
        {
            return _repository.All().ToList();
        }

        public WatchFolder Get(int id)
        {
            return _repository.Get(id);
        }

        public WatchFolder Add(WatchFolder watchFolder)
        {
            watchFolder.Path = watchFolder.Path.GetCleanPath();
            EnsureNoConflict(watchFolder.Path, 0);

            return _repository.Insert(watchFolder);
        }

        public WatchFolder Update(WatchFolder watchFolder)
        {
            var existing = _repository.Get(watchFolder.Id);
            watchFolder.Path = watchFolder.Path.GetCleanPath();
            EnsureNoConflict(watchFolder.Path, watchFolder.Id);

            // Scan state is owned by the scanner, not by the settings form
            watchFolder.LastScan = existing.LastScan;
            watchFolder.LastScanError = existing.LastScanError;
            watchFolder.LastScanDetail = existing.LastScanDetail;

            if (!existing.Path.PathEquals(watchFolder.Path))
            {
                _itemRepository.DeleteByWatchFolder(watchFolder.Id);
                watchFolder.LastScan = null;
                watchFolder.LastScanError = null;
                watchFolder.LastScanDetail = null;
            }

            return _repository.Update(watchFolder);
        }

        public void Delete(int id)
        {
            _itemRepository.DeleteByWatchFolder(id);
            _ruleRepository.DeleteByWatchFolder(id);
            _repository.Delete(id);
        }

        public string GetPathConflict(string path, int ignoreId = 0)
        {
            return FindPathConflict(path, ignoreId)?.Reason;
        }

        public WatchFolderPathConflict FindPathConflict(string path, int ignoreId = 0)
        {
            if (path.IsNullOrWhiteSpace() || !path.IsPathValid(PathValidationType.CurrentOs))
            {
                return new WatchFolderPathConflict { Reason = "WatchFolderInvalidPath" };
            }

            path = path.GetCleanPath();

            if (_diskProvider.GetPathRoot(path).PathEquals(path))
            {
                return new WatchFolderPathConflict { Reason = "WatchFolderIsDriveRoot", ConflictPath = path };
            }

            // Importing from (or above) the library would move the library onto itself
            foreach (var rootFolder in _rootFolderService.All().Select(r => r.Path))
            {
                if (Overlaps(rootFolder, path))
                {
                    return new WatchFolderPathConflict { Reason = "WatchFolderOverlapsRootFolder", ConflictPath = rootFolder };
                }
            }

            foreach (var (seriesId, seriesPath) in _seriesService.GetAllSeriesPaths())
            {
                if (Overlaps(seriesPath, path))
                {
                    return new WatchFolderPathConflict
                    {
                        Reason = "WatchFolderOverlapsRootFolder",
                        ConflictPath = seriesPath,
                        SiteTitle = GetSeriesTitle(seriesId)
                    };
                }
            }

            var appData = _appFolderInfo.AppDataFolder;

            if (Overlaps(appData, path))
            {
                return new WatchFolderPathConflict { Reason = "WatchFolderOverlapsAppData", ConflictPath = appData };
            }

            var otherWatchFolder = _repository.All().FirstOrDefault(w => w.Id != ignoreId && Overlaps(w.Path, path));

            if (otherWatchFolder != null)
            {
                return new WatchFolderPathConflict { Reason = "WatchFolderOverlapsWatchFolder", ConflictPath = otherWatchFolder.Path };
            }

            return null;
        }

        private static bool Overlaps(string existing, string path)
        {
            return existing.PathEquals(path) || existing.IsParentPath(path) || path.IsParentPath(existing);
        }

        private string GetSeriesTitle(int seriesId)
        {
            try
            {
                return _seriesService.GetSeries(seriesId)?.Title;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public WatchFolderHealth CheckAccess(WatchFolder watchFolder)
        {
            var health = new WatchFolderHealth();

            try
            {
                health.Exists = _diskProvider.FolderExists(watchFolder.Path);

                if (!health.Exists)
                {
                    health.Problem = "FolderMissing";
                    return health;
                }

                try
                {
                    using var entries = Directory.EnumerateFileSystemEntries(watchFolder.Path).GetEnumerator();
                    entries.MoveNext();
                    health.Readable = true;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
                {
                    health.Problem = "FolderNotReadable";
                    return health;
                }

                health.Writable = _diskProvider.FolderWritable(watchFolder.Path);

                if (!health.Writable && watchFolder.ImportMode == WatchFolderImportMode.Move)
                {
                    health.Problem = "WatchFolderNotWritableForMove";
                }
            }
            catch (Exception)
            {
                health.Problem = "FolderCheckFailed";
            }

            return health;
        }

        private void EnsureNoConflict(string path, int ignoreId)
        {
            var conflict = GetPathConflict(path, ignoreId);

            if (conflict != null)
            {
                throw new InvalidOperationException(conflict);
            }
        }
    }
}

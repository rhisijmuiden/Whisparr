using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Tv.Commands;

namespace NzbDrone.Core.Tv
{
    public static class SiteFolderMoveProblem
    {
        public const string SourceMissing = "SourceMissing";
        public const string RootFolderMissing = "RootFolderMissing";
        public const string RootFolderNotFound = "RootFolderNotFound";
        public const string InvalidFolderName = "InvalidFolderName";
        public const string SamePath = "SamePath";
        public const string DestinationInsideSource = "DestinationInsideSource";
        public const string DestinationNotEmpty = "DestinationNotEmpty";
        public const string DestinationUsedByOtherSite = "DestinationUsedByOtherSite";
        public const string NotEnoughSpace = "NotEnoughSpace";
        public const string MoveAlreadyQueued = "MoveAlreadyQueued";
    }

    public class SiteFolderMovePreview
    {
        public int SeriesId { get; set; }
        public string Title { get; set; }
        public string SourcePath { get; set; }
        public bool SourceExists { get; set; }
        public long SourceSize { get; set; }
        public int SourceFileCount { get; set; }
        public string CurrentRootFolderPath { get; set; }
        public bool IsInRootFolder { get; set; }
        public string SuggestedFolderName { get; set; }
        public string DestinationRootFolderPath { get; set; }
        public string FolderName { get; set; }
        public string DestinationPath { get; set; }
        public bool DestinationExists { get; set; }
        public bool SameVolume { get; set; }
        public long? AvailableSpace { get; set; }
        public List<string> Problems { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();

        public bool CanMove => Problems.Count == 0;
    }

    public class SiteFolderMoveResult
    {
        public SiteFolderMovePreview Preview { get; set; }
        public int? CommandId { get; set; }
    }

    public interface ISiteFolderMoveService
    {
        SiteFolderMovePreview Preview(int seriesId, string rootFolderPath, string folderName, bool includeSize = true);
        List<SiteFolderMovePreview> PreviewBulk(List<int> seriesIds, string rootFolderPath);
        SiteFolderMoveResult Move(int seriesId, string rootFolderPath, string folderName, bool moveFiles = true);
        List<Series> GetSitesOutsideRootFolders();
    }

    public class SiteFolderMoveService : ISiteFolderMoveService
    {
        private readonly ISeriesService _seriesService;
        private readonly IRootFolderService _rootFolderService;
        private readonly IBuildFileNames _fileNameBuilder;
        private readonly IDiskProvider _diskProvider;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly Logger _logger;

        public SiteFolderMoveService(ISeriesService seriesService,
                                     IRootFolderService rootFolderService,
                                     IBuildFileNames fileNameBuilder,
                                     IDiskProvider diskProvider,
                                     IManageCommandQueue commandQueueManager,
                                     Logger logger)
        {
            _seriesService = seriesService;
            _rootFolderService = rootFolderService;
            _fileNameBuilder = fileNameBuilder;
            _diskProvider = diskProvider;
            _commandQueueManager = commandQueueManager;
            _logger = logger;
        }

        public SiteFolderMovePreview Preview(int seriesId, string rootFolderPath, string folderName, bool includeSize = true)
        {
            var series = _seriesService.GetSeries(seriesId);
            var rootFolders = _rootFolderService.All().Select(r => r.Path).ToList();
            var currentRoot = rootFolders.FirstOrDefault(r => r.IsParentPath(series.Path));
            var suggested = _fileNameBuilder.GetSeriesFolder(series);

            var preview = new SiteFolderMovePreview
            {
                SeriesId = series.Id,
                Title = series.Title,
                SourcePath = series.Path,
                CurrentRootFolderPath = currentRoot ?? series.Path.GetParentPath(),
                IsInRootFolder = currentRoot != null,
                SuggestedFolderName = suggested,
                DestinationRootFolderPath = rootFolderPath,
                FolderName = folderName.IsNullOrWhiteSpace() ? suggested : folderName.Trim()
            };

            preview.SourceExists = series.Path.IsPathValid(PathValidationType.CurrentOs) && _diskProvider.FolderExists(series.Path);

            if (preview.SourceExists && includeSize)
            {
                try
                {
                    var files = _diskProvider.GetFiles(series.Path, true).ToList();
                    preview.SourceFileCount = files.Count;
                    preview.SourceSize = files.Sum(f => _diskProvider.GetFileSize(f));
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Unable to read size of '{0}'", series.Path);
                }
            }
            else if (!preview.SourceExists)
            {
                preview.Warnings.Add(SiteFolderMoveProblem.SourceMissing);
            }

            if (rootFolderPath.IsNullOrWhiteSpace() || !rootFolderPath.IsPathValid(PathValidationType.CurrentOs))
            {
                preview.Problems.Add(SiteFolderMoveProblem.RootFolderNotFound);
                return preview;
            }

            if (!rootFolders.Any(r => r.PathEquals(rootFolderPath)))
            {
                preview.Problems.Add(SiteFolderMoveProblem.RootFolderNotFound);
            }

            if (!IsValidFolderName(preview.FolderName))
            {
                preview.Problems.Add(SiteFolderMoveProblem.InvalidFolderName);
                return preview;
            }

            if (!_diskProvider.FolderExists(rootFolderPath))
            {
                preview.Problems.Add(SiteFolderMoveProblem.RootFolderMissing);
            }

            var destination = Path.Combine(rootFolderPath, preview.FolderName);
            preview.DestinationPath = destination;

            if (destination.PathEquals(series.Path))
            {
                preview.Problems.Add(SiteFolderMoveProblem.SamePath);
                return preview;
            }

            if (series.Path.IsParentPath(destination))
            {
                preview.Problems.Add(SiteFolderMoveProblem.DestinationInsideSource);
            }

            var otherSite = _seriesService.GetAllSeriesPaths()
                                          .Where(p => p.Key != series.Id)
                                          .Any(p => p.Value.PathEquals(destination) || p.Value.IsParentPath(destination) || destination.IsParentPath(p.Value));

            if (otherSite)
            {
                preview.Problems.Add(SiteFolderMoveProblem.DestinationUsedByOtherSite);
            }

            preview.DestinationExists = _diskProvider.FolderExists(destination);

            // A case-only rename of the same folder is fine; anything else in the way must be empty,
            // otherwise the move would silently merge two folders.
            if (preview.DestinationExists &&
                !destination.PathEquals(series.Path, StringComparison.InvariantCultureIgnoreCase) &&
                _diskProvider.GetFiles(destination, true).Any())
            {
                preview.Problems.Add(SiteFolderMoveProblem.DestinationNotEmpty);
            }

            var sourceMount = SafeMount(series.Path);
            var targetMount = SafeMount(_diskProvider.FolderExists(rootFolderPath) ? rootFolderPath : null);
            preview.SameVolume = sourceMount != null && targetMount != null && sourceMount.RootDirectory.PathEquals(targetMount.RootDirectory);

            if (_diskProvider.FolderExists(rootFolderPath))
            {
                preview.AvailableSpace = SafeAvailableSpace(rootFolderPath);
            }

            if (!preview.SameVolume && preview.AvailableSpace.HasValue && preview.AvailableSpace.Value < preview.SourceSize)
            {
                preview.Problems.Add(SiteFolderMoveProblem.NotEnoughSpace);
            }

            var pending = _commandQueueManager.All()
                                              .Any(c => c.Body is MoveSeriesCommand m && m.SeriesId == series.Id &&
                                                        (c.Status == CommandStatus.Queued || c.Status == CommandStatus.Started));

            if (pending)
            {
                preview.Problems.Add(SiteFolderMoveProblem.MoveAlreadyQueued);
            }

            return preview;
        }

        public List<SiteFolderMovePreview> PreviewBulk(List<int> seriesIds, string rootFolderPath)
        {
            // Sizes are skipped here: reading every file of many sites would make the preview slow.
            var previews = seriesIds.Distinct()
                                    .Select(id => Preview(id, rootFolderPath, null, false))
                                    .ToList();

            // Two selected sites must not end up in the same folder.
            foreach (var group in previews.Where(p => p.DestinationPath != null)
                                          .GroupBy(p => p.DestinationPath.ToLowerInvariant())
                                          .Where(g => g.Count() > 1))
            {
                foreach (var preview in group.Where(p => !p.Problems.Contains(SiteFolderMoveProblem.DestinationUsedByOtherSite)))
                {
                    preview.Problems.Add(SiteFolderMoveProblem.DestinationUsedByOtherSite);
                }
            }

            return previews;
        }

        public SiteFolderMoveResult Move(int seriesId, string rootFolderPath, string folderName, bool moveFiles = true)
        {
            var preview = Preview(seriesId, rootFolderPath, folderName);

            if (!preview.CanMove)
            {
                return new SiteFolderMoveResult { Preview = preview };
            }

            var series = _seriesService.GetSeries(seriesId);
            var sourcePath = series.Path;

            series.Path = preview.DestinationPath;
            series.RootFolderPath = preview.DestinationRootFolderPath;
            _seriesService.UpdateSeries(series);

            if (!moveFiles || !preview.SourceExists)
            {
                _logger.Info("Path of {0} changed from '{1}' to '{2}' without moving files", series.Title, sourcePath, preview.DestinationPath);
                return new SiteFolderMoveResult { Preview = preview };
            }

            var command = _commandQueueManager.Push(new MoveSeriesCommand
            {
                SeriesId = series.Id,
                SourcePath = sourcePath,
                DestinationPath = preview.DestinationPath
            },
                trigger: CommandTrigger.Manual);

            return new SiteFolderMoveResult { Preview = preview, CommandId = command.Id };
        }

        public List<Series> GetSitesOutsideRootFolders()
        {
            var rootFolders = _rootFolderService.All().Select(r => r.Path).ToList();

            if (rootFolders.Empty())
            {
                return new List<Series>();
            }

            return _seriesService.GetAllSeries()
                                 .Where(s => !rootFolders.Any(r => r.IsParentPath(s.Path)))
                                 .OrderBy(s => s.SortTitle)
                                 .ToList();
        }

        private static bool IsValidFolderName(string name)
        {
            if (name.IsNullOrWhiteSpace() || name == "." || name == "..")
            {
                return false;
            }

            return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                   name.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) < 0 &&
                   !name.EndsWith(".") &&
                   !name.EndsWith(" ");
        }

        private IMount SafeMount(string path)
        {
            if (path.IsNullOrWhiteSpace())
            {
                return null;
            }

            try
            {
                return _diskProvider.GetMount(path);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Unable to get mount of '{0}'", path);
                return null;
            }
        }

        private long? SafeAvailableSpace(string path)
        {
            try
            {
                return _diskProvider.GetAvailableSpace(path);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Unable to get free space of '{0}'", path);
                return null;
            }
        }
    }
}

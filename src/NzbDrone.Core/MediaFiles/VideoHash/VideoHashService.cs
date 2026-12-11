using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MediaFiles.VideoHash
{
    public interface IVideoHashService
    {
        string GetHash(LocalEpisode localEpisode);
        string TryComputeHash(string path);
        List<DuplicateGroup> GetDuplicateGroups();
        List<EpisodeFile> FindDuplicates(string osHash, string excludePath = null);
    }

    public class DuplicateGroup
    {
        public string OsHash { get; set; }
        public long Size { get; set; }
        public List<EpisodeFile> Files { get; set; }
    }

    public class VideoHashService : IVideoHashService, IExecute<ComputeVideoHashesCommand>
    {
        private const int BatchSize = 250;

        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly ISeriesService _seriesService;
        private readonly IDiskProvider _diskProvider;
        private readonly IConfigService _configService;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly Logger _logger;

        public VideoHashService(IMediaFileRepository mediaFileRepository,
                                ISeriesService seriesService,
                                IDiskProvider diskProvider,
                                IConfigService configService,
                                IManageCommandQueue commandQueueManager,
                                Logger logger)
        {
            _configService = configService;
            _commandQueueManager = commandQueueManager;
            _mediaFileRepository = mediaFileRepository;
            _seriesService = seriesService;
            _diskProvider = diskProvider;
            _logger = logger;
        }

        public string GetHash(LocalEpisode localEpisode)
        {
            if (localEpisode.OsHash.IsNullOrWhiteSpace())
            {
                localEpisode.OsHash = TryComputeHash(localEpisode.Path);
            }

            return localEpisode.OsHash;
        }

        public string TryComputeHash(string path)
        {
            if (path.IsNullOrWhiteSpace() || !_diskProvider.FileExists(path))
            {
                return null;
            }

            try
            {
                return OsHash.Compute(path);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Unable to hash '{0}'", path);
                return null;
            }
        }

        public List<EpisodeFile> FindDuplicates(string osHash, string excludePath = null)
        {
            if (osHash.IsNullOrWhiteSpace())
            {
                return new List<EpisodeFile>();
            }

            var seriesPaths = _seriesService.GetAllSeriesPaths();

            return _mediaFileRepository.GetFilesByOsHash(osHash)
                                       .Where(f => excludePath == null || !string.Equals(GetFullPath(f, seriesPaths), excludePath, StringComparison.OrdinalIgnoreCase))
                                       .ToList();
        }

        public List<DuplicateGroup> GetDuplicateGroups()
        {
            return _mediaFileRepository.GetFilesWithDuplicateOsHash()
                                       .GroupBy(f => f.OsHash)
                                       .Where(g => g.Count() > 1)
                                       .Select(g => new DuplicateGroup
                                       {
                                           OsHash = g.Key,
                                           Size = g.Max(f => f.Size),
                                           Files = g.OrderBy(f => f.DateAdded).ToList()
                                       })
                                       .OrderByDescending(g => g.Size)
                                       .ToList();
        }

        public void Execute(ComputeVideoHashesCommand message)
        {
            var total = 0;
            var seriesPaths = _seriesService.GetAllSeriesPaths();

            while (true)
            {
                var files = _mediaFileRepository.GetFilesWithoutOsHash(BatchSize);

                if (files.Empty())
                {
                    break;
                }

                foreach (var file in files)
                {
                    var hash = TryComputeHash(GetFullPath(file, seriesPaths));

                    // Unreadable files get an empty hash so a missing file is not retried on every run.
                    file.OsHash = hash ?? string.Empty;
                }

                _mediaFileRepository.SetFields(files, f => f.OsHash);
                total += files.Count;

                _logger.ProgressInfo("Hashed {0} video files", total);
            }

            _logger.ProgressInfo("Finished hashing video files ({0} new)", total);

            if (_configService.AutoRemoveSmallerDuplicates)
            {
                _commandQueueManager.Push(new RemoveSmallerDuplicatesCommand());
            }
        }

        public static string GetFullPath(EpisodeFile file, Dictionary<int, string> seriesPaths)
        {
            if (file.Path.IsNotNullOrWhiteSpace())
            {
                return file.Path;
            }

            if (seriesPaths != null && seriesPaths.TryGetValue(file.SeriesId, out var seriesPath) && seriesPath.IsNotNullOrWhiteSpace())
            {
                return System.IO.Path.Combine(seriesPath, file.RelativePath);
            }

            return file.RelativePath;
        }
    }
}

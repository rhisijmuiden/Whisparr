using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MediaFiles.VideoHash
{
    public interface IDuplicateCleanupService
    {
        List<DuplicateCleanupGroup> GetPlan();
        DuplicateCleanupResult RemoveSmallerDuplicates();
    }

    public enum DuplicateCleanupMatch
    {
        Identical,
        SameScene
    }

    public class DuplicateCleanupGroup
    {
        public DuplicateCleanupMatch Match { get; set; }
        public EpisodeFile Keep { get; set; }
        public List<EpisodeFile> Remove { get; set; }
        public long Savings => Remove.Sum(f => f.Size);
    }

    public class DuplicateCleanupResult
    {
        public int Removed { get; set; }
        public long FreedBytes { get; set; }
        public int Skipped { get; set; }
    }

    public class RemoveSmallerDuplicatesCommand : Command
    {
        public override bool SendUpdatesToClient => true;
        public override bool UpdateScheduledTask => false;
    }

    public class DuplicateCleanupService : IDuplicateCleanupService, IExecute<RemoveSmallerDuplicatesCommand>
    {
        // 2024-09-12, 2024.09.12, 2024_09_12 or the short scene style 24.09.12.
        private static readonly Regex LongDateRegex = new Regex(@"(?<!\d)(?<y>(?:19|20)\d{2})[-._ ](?<m>[01]\d)[-._ ](?<d>[0-3]\d)(?!\d)", RegexOptions.Compiled);
        private static readonly Regex ShortDateRegex = new Regex(@"(?<![\d])(?<y>\d{2})\.(?<m>[01]\d)\.(?<d>[0-3]\d)(?![\d])", RegexOptions.Compiled);

        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IMediaFileService _mediaFileService;
        private readonly IEpisodeService _episodeService;
        private readonly ISeriesService _seriesService;
        private readonly IRecycleBinProvider _recycleBinProvider;
        private readonly IDiskProvider _diskProvider;
        private readonly IEventAggregator _eventAggregator;
        private readonly Logger _logger;

        public DuplicateCleanupService(IMediaFileRepository mediaFileRepository,
                                       IMediaFileService mediaFileService,
                                       IEpisodeService episodeService,
                                       ISeriesService seriesService,
                                       IRecycleBinProvider recycleBinProvider,
                                       IDiskProvider diskProvider,
                                       IEventAggregator eventAggregator,
                                       Logger logger)
        {
            _mediaFileRepository = mediaFileRepository;
            _mediaFileService = mediaFileService;
            _episodeService = episodeService;
            _seriesService = seriesService;
            _recycleBinProvider = recycleBinProvider;
            _diskProvider = diskProvider;
            _eventAggregator = eventAggregator;
            _logger = logger;
        }

        public List<DuplicateCleanupGroup> GetPlan()
        {
            var files = new Dictionary<int, EpisodeFile>();
            var linkedFileIds = new HashSet<int>();
            var sameScene = new HashSet<int>();

            // Union-find over file ids: identical hashes and "orphan file of an already imported scene" both join a group.
            var parent = new Dictionary<int, int>();

            int Find(int id)
            {
                while (parent[id] != id)
                {
                    parent[id] = parent[parent[id]];
                    id = parent[id];
                }

                return id;
            }

            void Add(EpisodeFile file)
            {
                if (!files.ContainsKey(file.Id))
                {
                    files[file.Id] = file;
                    parent[file.Id] = file.Id;
                }
            }

            void Union(int a, int b)
            {
                var ra = Find(a);
                var rb = Find(b);

                if (ra != rb)
                {
                    parent[rb] = ra;
                }
            }

            foreach (var hashGroup in _mediaFileRepository.GetFilesWithDuplicateOsHash().GroupBy(f => f.OsHash))
            {
                var list = hashGroup.ToList();
                list.ForEach(Add);

                for (var i = 1; i < list.Count; i++)
                {
                    Union(list[0].Id, list[i].Id);
                }
            }

            var orphans = _mediaFileRepository.GetFilesWithoutEpisodes();
            var seriesIds = files.Values.Select(f => f.SeriesId).Concat(orphans.Select(f => f.SeriesId)).Distinct().ToList();
            var episodes = seriesIds.Any() ? _episodeService.GetEpisodesBySeries(seriesIds) : new List<Episode>();

            foreach (var episode in episodes.Where(e => e.EpisodeFileId > 0))
            {
                linkedFileIds.Add(episode.EpisodeFileId);
            }

            var episodesBySeriesAndDate = episodes.Where(e => !e.IsMovie && e.EpisodeFileId > 0 && e.AirDate.IsNotNullOrWhiteSpace())
                                                  .GroupBy(e => (e.SeriesId, e.AirDate))
                                                  .ToDictionary(g => g.Key, g => g.ToList());

            var sceneMatches = new List<(EpisodeFile Orphan, int FileId)>();

            foreach (var orphan in orphans)
            {
                var airDate = ParseAirDate(orphan.RelativePath);

                // Only an unambiguous match counts: two scenes released on the same day are not duplicates.
                if (airDate != null &&
                    episodesBySeriesAndDate.TryGetValue((orphan.SeriesId, airDate), out var sameDay) &&
                    sameDay.Count == 1 &&
                    sameDay[0].EpisodeFileId != orphan.Id)
                {
                    sceneMatches.Add((orphan, sameDay[0].EpisodeFileId));
                }
            }

            var missing = sceneMatches.Select(m => m.FileId).Where(id => !files.ContainsKey(id)).Distinct().ToList();

            if (missing.Any())
            {
                _mediaFileService.Get(missing).ForEach(Add);
            }

            foreach (var (orphan, fileId) in sceneMatches)
            {
                if (!files.ContainsKey(fileId))
                {
                    continue;
                }

                Add(orphan);
                Union(fileId, orphan.Id);
                sameScene.Add(orphan.Id);
                sameScene.Add(fileId);
            }

            return files.Values
                        .GroupBy(f => Find(f.Id))
                        .Where(g => g.Count() > 1)
                        .Select(g =>
                        {
                            var ordered = g.OrderByDescending(f => f.Size)
                                           .ThenByDescending(f => linkedFileIds.Contains(f.Id))
                                           .ThenBy(f => f.DateAdded)
                                           .ThenBy(f => f.Id)
                                           .ToList();

                            return new DuplicateCleanupGroup
                            {
                                Match = g.Any(f => sameScene.Contains(f.Id)) && g.Select(f => f.Size).Distinct().Count() > 1
                                    ? DuplicateCleanupMatch.SameScene
                                    : DuplicateCleanupMatch.Identical,
                                Keep = ordered[0],
                                Remove = ordered.Skip(1).ToList()
                            };
                        })
                        .OrderByDescending(g => g.Savings)
                        .ToList();
        }

        public DuplicateCleanupResult RemoveSmallerDuplicates()
        {
            var result = new DuplicateCleanupResult();
            var plan = GetPlan();

            if (plan.Empty())
            {
                return result;
            }

            var series = _seriesService.GetSeries(plan.SelectMany(g => g.Remove.Append(g.Keep)).Select(f => f.SeriesId).Distinct())
                                       .ToDictionary(s => s.Id);

            foreach (var group in plan)
            {
                if (!series.TryGetValue(group.Keep.SeriesId, out var keepSeries))
                {
                    result.Skipped += group.Remove.Count;
                    continue;
                }

                var keepPath = VideoHashService.GetFullPath(group.Keep, new Dictionary<int, string> { { keepSeries.Id, keepSeries.Path } });

                // Never remove a copy when the file we keep is not actually there.
                if (!_diskProvider.FileExists(keepPath))
                {
                    _logger.Warn("Not removing duplicates of {0}: the file to keep is missing from disk", keepPath);
                    result.Skipped += group.Remove.Count;
                    continue;
                }

                foreach (var file in group.Remove)
                {
                    try
                    {
                        RemoveFile(file, group.Keep, series);
                        result.Removed++;
                        result.FreedBytes += file.Size;
                    }
                    catch (Exception ex)
                    {
                        _logger.Error(ex, "Unable to remove duplicate {0}", file.RelativePath);
                        result.Skipped++;
                    }
                }
            }

            _eventAggregator.PublishEvent(new DeleteCompletedEvent());

            return result;
        }

        public void Execute(RemoveSmallerDuplicatesCommand message)
        {
            var result = RemoveSmallerDuplicates();

            _logger.ProgressInfo("Removed {0} duplicate files ({1} freed, {2} skipped)",
                result.Removed,
                result.FreedBytes.SizeSuffix(),
                result.Skipped);
        }

        private void RemoveFile(EpisodeFile file, EpisodeFile keep, Dictionary<int, Series> series)
        {
            // Episodes that pointed at the removed copy move over to the copy we keep (same site),
            // or are unmonitored (other site) so the removed copy is not downloaded again.
            var episodes = _episodeService.GetEpisodesByFileId(file.Id);

            if (series.TryGetValue(file.SeriesId, out var fileSeries))
            {
                var fullPath = VideoHashService.GetFullPath(file, new Dictionary<int, string> { { fileSeries.Id, fileSeries.Path } });

                if (_diskProvider.FileExists(fullPath))
                {
                    _logger.Info("Removing smaller duplicate {0} (keeping {1})", fullPath, keep.RelativePath);

                    var subfolder = _diskProvider.GetParentFolder(fileSeries.Path).GetRelativePath(_diskProvider.GetParentFolder(fullPath));
                    _recycleBinProvider.DeleteFile(fullPath, subfolder);
                }
            }

            // Upgrade: the scene still has a file, so the episode must not be unmonitored.
            _mediaFileService.Delete(file, DeleteMediaFileReason.Upgrade);

            if (episodes.Empty())
            {
                return;
            }

            var sameSite = episodes.Where(e => e.SeriesId == keep.SeriesId).ToList();
            var otherSite = episodes.Where(e => e.SeriesId != keep.SeriesId).ToList();

            if (sameSite.Any())
            {
                foreach (var episode in sameSite)
                {
                    episode.EpisodeFileId = keep.Id;
                }

                _episodeService.UpdateEpisodes(sameSite);
            }

            if (otherSite.Any())
            {
                _episodeService.SetMonitored(otherSite.Select(e => e.Id), false);
            }
        }

        public static string ParseAirDate(string relativePath)
        {
            if (relativePath.IsNullOrWhiteSpace())
            {
                return null;
            }

            var name = System.IO.Path.GetFileNameWithoutExtension(relativePath);

            var match = LongDateRegex.Match(name);
            var year = 0;

            if (match.Success)
            {
                year = int.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture);
            }
            else
            {
                match = ShortDateRegex.Match(name);

                if (!match.Success)
                {
                    return null;
                }

                year = 2000 + int.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture);
            }

            var month = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
            var day = int.Parse(match.Groups["d"].Value, CultureInfo.InvariantCulture);

            if (month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
            {
                return null;
            }

            return new DateTime(year, month, day).ToString(Episode.AIR_DATE_FORMAT, CultureInfo.InvariantCulture);
        }
    }
}

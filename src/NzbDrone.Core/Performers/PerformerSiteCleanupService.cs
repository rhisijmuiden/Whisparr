using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Performers
{
    public class PerformerSiteCleanupItem
    {
        public int SeriesId { get; set; }
        public string Title { get; set; }
        public string Path { get; set; }
        public int SceneCount { get; set; }
        public int FileCount { get; set; }
        public long Size { get; set; }
        public List<string> Performers { get; set; } = new List<string>();
    }

    public interface IPerformerSiteCleanupService
    {
        List<PerformerSiteCleanupItem> GetCandidates();
    }

    /// <summary>
    /// Following a performer used to add every site with a scene of that performer. This moves the files of those
    /// sites to the folder of the performer and takes the sites out of the library.
    /// </summary>
    public class PerformerSiteCleanupService : IPerformerSiteCleanupService, IExecute<PerformerSiteCleanupCommand>
    {
        private readonly ISeriesService _seriesService;
        private readonly IEpisodeService _episodeService;
        private readonly IMediaFileService _mediaFileService;
        private readonly IMoveEpisodeFiles _episodeFileMover;
        private readonly IDiskProvider _diskProvider;
        private readonly IDiskTransferService _diskTransferService;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly Logger _logger;

        public PerformerSiteCleanupService(ISeriesService seriesService,
                                           IEpisodeService episodeService,
                                           IMediaFileService mediaFileService,
                                           IMoveEpisodeFiles episodeFileMover,
                                           IDiskProvider diskProvider,
                                           IDiskTransferService diskTransferService,
                                           IManageCommandQueue commandQueueManager,
                                           Logger logger)
        {
            _seriesService = seriesService;
            _episodeService = episodeService;
            _mediaFileService = mediaFileService;
            _episodeFileMover = episodeFileMover;
            _diskProvider = diskProvider;
            _diskTransferService = diskTransferService;
            _commandQueueManager = commandQueueManager;
            _logger = logger;
        }

        public List<PerformerSiteCleanupItem> GetCandidates()
        {
            return FindSites(null).Select(s => new PerformerSiteCleanupItem
            {
                SeriesId = s.Site.Id,
                Title = s.Site.Title,
                Path = s.Site.Path,
                SceneCount = s.PerformerSceneCount,
                FileCount = s.Files.Count,
                Size = s.Files.Sum(f => f.File.Size),
                Performers = s.Performers
            })
            .OrderBy(s => s.Title)
            .ToList();
        }

        public void Execute(PerformerSiteCleanupCommand message)
        {
            if (message.SeriesIds == null || message.SeriesIds.Empty())
            {
                return;
            }

            // Looked up again, the library can have changed since the list was shown
            var sites = FindSites(message.SeriesIds.ToHashSet());
            var changedPerformers = new HashSet<int>();
            var removed = 0;
            var moved = 0;

            foreach (var site in sites)
            {
                _logger.ProgressInfo("Moving the scenes of {0} to the folders of followed performers", site.Site.Title);

                var complete = true;

                foreach (var file in site.Files)
                {
                    if (MoveFile(site.Site, file))
                    {
                        changedPerformers.Add(file.Performer.Id);
                        moved++;
                    }
                    else
                    {
                        complete = false;
                    }
                }

                if (!complete)
                {
                    _logger.Warn("{0} stays in the library, not all of its files could be moved", site.Site.Title);
                    continue;
                }

                // Never with its files: everything we know about has been moved, what is left is not ours to delete
                _seriesService.DeleteSeries(new List<int> { site.Site.Id }, false, false);
                RemoveEmptyFolder(site.Site);
                removed++;
            }

            foreach (var id in changedPerformers)
            {
                _commandQueueManager.Push(new RescanSeriesCommand(id));
            }

            _logger.ProgressInfo("Moved {0} files and removed {1} of {2} sites", moved, removed, message.SeriesIds.Count);
        }

        private List<CleanupSite> FindSites(HashSet<int> seriesIds)
        {
            var allSeries = _seriesService.GetAllSeries();
            var performers = allSeries.Where(s => s.IsPerformer).ToDictionary(s => s.Id);

            if (performers.Empty())
            {
                return new List<CleanupSite>();
            }

            var performerScenes = _episodeService.GetEpisodesBySeries(performers.Keys.ToList())
                                                 .Where(e => e.IsPerformerScene && e.TvdbId > 0)
                                                 .ToLookup(e => e.TvdbId);

            var siteIds = performerScenes.SelectMany(g => g).Select(e => e.SiteId).ToHashSet();

            // That is how following added them: nothing new is monitored. Sites that were added for themselves usually do.
            var sites = allSeries.Where(s => !s.IsPerformer && !s.MoviesOnly && s.MonitorNewItems == NewItemMonitorTypes.None && s.AddOptions == null)
                                 .Where(s => siteIds.Contains(s.TvdbId))
                                 .Where(s => seriesIds == null || seriesIds.Contains(s.Id))
                                 .ToList();

            return sites.Select(s => Inspect(s, performerScenes, performers)).Where(s => s != null).ToList();
        }

        private CleanupSite Inspect(Series site, ILookup<int, Episode> performerScenes, Dictionary<int, Series> performers)
        {
            var episodes = _episodeService.GetEpisodeBySeries(site.Id);

            // Something else in this site is wanted or there, so it is not only here for the performers
            if (episodes.Any(e => (e.IsMovie || e.Monitored || e.HasFile) && (e.IsMovie || !performerScenes.Contains(e.TvdbId))))
            {
                return null;
            }

            var result = new CleanupSite { Site = site };

            foreach (var file in _mediaFileService.GetFilesBySeries(site.Id))
            {
                var inFile = episodes.Where(e => e.EpisodeFileId == file.Id).ToList();

                // All scenes in the file have to go to one performer that does not have them yet
                var target = inFile.Empty() ? null : performers.Values.OrderByDescending(p => p.Monitored)
                                                                      .ThenBy(p => p.Id)
                                                                      .Select(p => new { Performer = p, Scenes = inFile.Select(e => performerScenes[e.TvdbId].FirstOrDefault(s => s.SeriesId == p.Id)).ToList() })
                                                                      .FirstOrDefault(p => p.Scenes.All(s => s is { HasFile: false }));

                if (target == null)
                {
                    return null;
                }

                result.Files.Add(new CleanupFile { File = file, SiteScenes = inFile, Performer = target.Performer, PerformerScenes = target.Scenes });
            }

            var shared = episodes.Where(e => performerScenes.Contains(e.TvdbId)).ToList();

            result.PerformerSceneCount = shared.Count;
            result.Performers = shared.SelectMany(e => performerScenes[e.TvdbId]).Select(e => performers[e.SeriesId].Title).Distinct().OrderBy(t => t).ToList();

            return result.PerformerSceneCount > 0 ? result : null;
        }

        private bool MoveFile(Series site, CleanupFile item)
        {
            var file = item.File;
            var oldRelativePath = file.RelativePath;
            var oldPath = Path.Combine(site.Path, oldRelativePath);

            try
            {
                file.Path = oldPath;
                _episodeFileMover.MoveEpisodeFile(file, item.Performer, item.PerformerScenes);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Couldn't move '{0}' to the folder of {1}", oldPath, item.Performer.Title);
                file.RelativePath = oldRelativePath;

                return false;
            }

            var newPath = Path.Combine(item.Performer.Path, file.RelativePath);

            file.Path = newPath;
            file.SeriesId = item.Performer.Id;
            _mediaFileService.Update(file);

            for (var i = 0; i < item.PerformerScenes.Count; i++)
            {
                item.PerformerScenes[i].EpisodeFileId = file.Id;
                item.PerformerScenes[i].Monitored = true;
                item.SiteScenes[i].EpisodeFileId = 0;
                item.SiteScenes[i].Monitored = false;
            }

            _episodeService.UpdateEpisodes(item.PerformerScenes.Concat(item.SiteScenes).ToList());
            MoveExtraFiles(oldPath, newPath);

            return true;
        }

        // Subtitles and such have the name of the video, they go along
        private void MoveExtraFiles(string oldPath, string newPath)
        {
            try
            {
                var oldName = Path.GetFileNameWithoutExtension(oldPath) + ".";
                var newName = Path.Combine(Path.GetDirectoryName(newPath), Path.GetFileNameWithoutExtension(newPath) + ".");

                foreach (var extra in _diskProvider.GetFiles(Path.GetDirectoryName(oldPath), false).ToList())
                {
                    var name = Path.GetFileName(extra);

                    if (name.StartsWith(oldName, StringComparison.OrdinalIgnoreCase) && !MediaFileExtensions.Extensions.Contains(Path.GetExtension(extra)))
                    {
                        _diskTransferService.TransferFile(extra, string.Concat(newName, name.AsSpan(oldName.Length)), TransferMode.Move);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Couldn't move the subtitles and other files that belong to '{0}'", oldPath);
            }
        }

        private void RemoveEmptyFolder(Series site)
        {
            try
            {
                if (!_diskProvider.FolderExists(site.Path))
                {
                    return;
                }

                if (_diskProvider.GetFiles(site.Path, true).Any())
                {
                    _logger.Info("Folder '{0}' is not empty, it stays on disk", site.Path);
                    return;
                }

                _diskProvider.DeleteFolder(site.Path, true);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Couldn't remove the empty folder '{0}'", site.Path);
            }
        }

        private class CleanupSite
        {
            public Series Site { get; set; }
            public int PerformerSceneCount { get; set; }
            public List<string> Performers { get; set; }
            public List<CleanupFile> Files { get; } = new List<CleanupFile>();
        }

        private class CleanupFile
        {
            public EpisodeFile File { get; set; }
            public List<Episode> SiteScenes { get; set; }
            public Series Performer { get; set; }
            public List<Episode> PerformerScenes { get; set; }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.ImportLists;
using NzbDrone.Core.ImportLists.TPDb;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Commands;

namespace NzbDrone.Core.Performers
{
    public interface IPerformerFolderService
    {
        Series Find(string performerId);

        /// <summary>Makes the folder of a followed performer when it is not there yet.</summary>
        Series EnsureFolder(ImportListDefinition follow);

        /// <summary>The same, and looks for new scenes right away.</summary>
        void Refresh(ImportListDefinition follow);

        /// <summary>Follows the performer again when the folder was kept after unfollowing.</summary>
        void Resume(ImportListDefinition follow);

        /// <summary>Stops looking for scenes. A folder with files stays, one without goes.</summary>
        void Release(string performerId);
    }

    public class PerformerFolderService : IPerformerFolderService
    {
        private readonly ISeriesService _seriesService;
        private readonly IEpisodeService _episodeService;
        private readonly IAddSeriesService _addSeriesService;
        private readonly IBuildFileNames _fileNameBuilder;
        private readonly IConfigService _configService;
        private readonly IDiskProvider _diskProvider;
        private readonly IMediaFileAttributeService _mediaFileAttributeService;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly Logger _logger;
        private readonly object _addLock = new object();

        public PerformerFolderService(ISeriesService seriesService,
                                      IEpisodeService episodeService,
                                      IAddSeriesService addSeriesService,
                                      IBuildFileNames fileNameBuilder,
                                      IConfigService configService,
                                      IDiskProvider diskProvider,
                                      IMediaFileAttributeService mediaFileAttributeService,
                                      IManageCommandQueue commandQueueManager,
                                      Logger logger)
        {
            _seriesService = seriesService;
            _episodeService = episodeService;
            _addSeriesService = addSeriesService;
            _fileNameBuilder = fileNameBuilder;
            _configService = configService;
            _diskProvider = diskProvider;
            _mediaFileAttributeService = mediaFileAttributeService;
            _commandQueueManager = commandQueueManager;
            _logger = logger;
        }

        public Series Find(string performerId)
        {
            var id = Normalize(performerId);

            return id == null ? null : _seriesService.FindByPerformerId(id);
        }

        public Series EnsureFolder(ImportListDefinition follow)
        {
            var settings = (TPDbPerformerSettings)follow.Settings;

            // Two syncs at the same time must not make two folders
            lock (_addLock)
            {
                return Find(settings.PerformerId) ?? Add(follow, settings);
            }
        }

        public void Refresh(ImportListDefinition follow)
        {
            var existing = Find(((TPDbPerformerSettings)follow.Settings).PerformerId);

            if (existing == null)
            {
                // A new folder is refreshed anyway
                EnsureFolder(follow);
                return;
            }

            _commandQueueManager.Push(new RefreshSeriesCommand(new List<int> { existing.Id }));
        }

        public void Resume(ImportListDefinition follow)
        {
            var existing = Find(((TPDbPerformerSettings)follow.Settings).PerformerId);

            if (existing is { Monitored: false })
            {
                existing.Monitored = true;
                _seriesService.UpdateSeries(existing);
            }

            Refresh(follow);
        }

        public void Release(string performerId)
        {
            var folder = Find(performerId);

            if (folder == null)
            {
                return;
            }

            if (_episodeService.GetEpisodeBySeries(folder.Id).Any(e => e.HasFile))
            {
                _logger.Info("No longer following {0}, the folder stays because it has files", folder.Title);
                folder.Monitored = false;
                _seriesService.UpdateSeries(folder);
                return;
            }

            _logger.Info("No longer following {0}, removing the empty folder from the library", folder.Title);
            _seriesService.DeleteSeries(new List<int> { folder.Id }, false, false);
            RemoveEmptyFromDisk(folder.Path);
        }

        private Series Add(ImportListDefinition follow, TPDbPerformerSettings settings)
        {
            if (_configService.TpdbApiKey.IsNullOrWhiteSpace())
            {
                _logger.Warn("Can't make a folder for '{0}', the scenes of a performer need a ThePornDB API key (Settings > Metadata Source)", follow.Name);
                return null;
            }

            var id = Normalize(settings.PerformerId);

            if (id == null)
            {
                return null;
            }

            var performer = new Series
            {
                // Sites have a positive number, so this never looks like one
                TvdbId = _seriesService.AllSeriesTvdbIds().Append(0).Min() - 1,
                PerformerId = id,
                Title = settings.PerformerName.IsNotNullOrWhiteSpace() ? settings.PerformerName.Trim() : follow.Name,
                Ratings = new Ratings(),
                RootFolderPath = follow.RootFolderPath,
                QualityProfileId = follow.QualityProfileId,
                Tags = follow.Tags ?? new HashSet<int>(),
                Monitored = true,
                MonitorNewItems = NewItemMonitorTypes.All,
                AddOptions = new AddSeriesOptions
                {
                    Monitor = MonitorTypes.All,
                    SearchForMissingEpisodes = follow.SearchForMissingEpisodes
                }
            };

            if (settings.PerformerImage.IsNotNullOrWhiteSpace())
            {
                performer.Images.Add(new MediaCover.MediaCover(MediaCoverTypes.Poster, settings.PerformerImage));
            }

            performer.TitleSlug = GetSlug(performer.Title, id);
            performer.Path = GetPath(performer);

            _logger.Info("Making a folder for performer {0}: {1}", performer.Title, performer.Path);

            var added = _addSeriesService.AddSeries(performer);
            CreateOnDisk(added);

            return added;
        }

        // The folder of a site comes with its first scene, the one of a performer is there as soon as the performer is followed
        private void CreateOnDisk(Series performer)
        {
            try
            {
                // Without the root folder its disk is not connected
                if (_diskProvider.FolderExists(performer.RootFolderPath) && !_diskProvider.FolderExists(performer.Path))
                {
                    _diskProvider.CreateFolder(performer.Path);
                    _mediaFileAttributeService.SetFolderPermissions(performer.Path);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Couldn't create folder '{0}', it will be made with the first scene", performer.Path);
            }
        }

        private void RemoveEmptyFromDisk(string path)
        {
            try
            {
                if (_diskProvider.FolderExists(path) && _diskProvider.FolderEmpty(path))
                {
                    _diskProvider.DeleteFolder(path, false);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Couldn't remove empty folder '{0}'", path);
            }
        }

        // Many performers have a site with their own name, that keeps its address and folder
        private string GetSlug(string name, string performerId)
        {
            var slug = $"performer-{name.ToUrlSlug()}".Trim('-');

            return _seriesService.FindByTitleSlug(slug) == null ? slug : $"{slug}-{performerId.ToLowerInvariant()}";
        }

        private string GetPath(Series performer)
        {
            var used = _seriesService.GetAllSeriesPaths().Values.Where(p => p.IsNotNullOrWhiteSpace()).ToList();
            var folder = _fileNameBuilder.GetSeriesFolder(performer);

            return new[] { folder, $"{folder} (Performer)", $"{folder} ({performer.PerformerId})" }
                .Select(f => Path.Combine(performer.RootFolderPath, f))
                .First(p => used.None(u => u.PathEquals(p)) || p.EndsWith($"({performer.PerformerId})"));
        }

        private static string Normalize(string performerId)
        {
            return performerId.IsNullOrWhiteSpace() ? null : performerId.Trim().ToLowerInvariant();
        }
    }
}

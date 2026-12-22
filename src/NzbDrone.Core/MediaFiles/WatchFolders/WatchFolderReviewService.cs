using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    public interface IWatchFolderReviewService
    {
        List<Episode> GetCandidates(int itemId);

        /// <summary>
        /// Imports a file from the review queue as the chosen scene (or the suggested one). With remember,
        /// later files in the same folder go to the same site without asking.
        /// </summary>
        WatchFolderItem Approve(int itemId, int? episodeId, bool remember);

        /// <summary>
        /// Scenes to pick from by hand: of the site the file belongs to, or of every site when that is unknown.
        /// </summary>
        List<Episode> SearchScenes(int itemId, string term);

        /// <summary>
        /// Deletes a file from the watch folder because the library already has exactly the same video.
        /// </summary>
        void RemoveDuplicate(int itemId);

        List<WatchFolderRule> GetRules();
        void DeleteRule(int id);
    }

    public class WatchFolderReviewService : IWatchFolderReviewService
    {
        private const int MaximumSearchResults = 25;
        private const int MinimumSearchLength = 3;
        private const int CompareBlocks = 32;
        private const int CompareBlockSize = 64 * 1024;
        private const string CheckExtension = ".whisparr-check";

        private readonly IWatchFolderService _watchFolderService;
        private readonly IWatchFolderItemRepository _itemRepository;
        private readonly IWatchFolderRuleRepository _ruleRepository;
        private readonly IEpisodeService _episodeService;
        private readonly ISeriesService _seriesService;
        private readonly IMakeImportDecision _importDecisionMaker;
        private readonly IImportApprovedEpisodes _importApprovedEpisodes;
        private readonly IVideoHashService _videoHashService;
        private readonly IRecycleBinProvider _recycleBinProvider;
        private readonly IDiskProvider _diskProvider;
        private readonly Logger _logger;

        public WatchFolderReviewService(IWatchFolderService watchFolderService,
                                        IWatchFolderItemRepository itemRepository,
                                        IWatchFolderRuleRepository ruleRepository,
                                        IEpisodeService episodeService,
                                        ISeriesService seriesService,
                                        IMakeImportDecision importDecisionMaker,
                                        IImportApprovedEpisodes importApprovedEpisodes,
                                        IVideoHashService videoHashService,
                                        IRecycleBinProvider recycleBinProvider,
                                        IDiskProvider diskProvider,
                                        Logger logger)
        {
            _watchFolderService = watchFolderService;
            _itemRepository = itemRepository;
            _ruleRepository = ruleRepository;
            _episodeService = episodeService;
            _seriesService = seriesService;
            _importDecisionMaker = importDecisionMaker;
            _importApprovedEpisodes = importApprovedEpisodes;
            _videoHashService = videoHashService;
            _recycleBinProvider = recycleBinProvider;
            _diskProvider = diskProvider;
            _logger = logger;
        }

        public List<Episode> GetCandidates(int itemId)
        {
            var item = _itemRepository.Get(itemId);
            var ids = ParseIds(item.CandidateEpisodeIds);

            if (item.EpisodeId.HasValue && !ids.Contains(item.EpisodeId.Value))
            {
                ids.Insert(0, item.EpisodeId.Value);
            }

            // Keep the order, the best candidate comes first
            return ids.Any() ? _episodeService.GetEpisodes(ids).OrderBy(e => ids.IndexOf(e.Id)).ToList() : new List<Episode>();
        }

        public List<Episode> SearchScenes(int itemId, string term)
        {
            var words = SceneSuggester.GetWords(term);

            if (!words.Any())
            {
                return new List<Episode>();
            }

            var item = _itemRepository.Get(itemId);

            if (!item.SeriesId.HasValue && words.Max(w => w.Length) < MinimumSearchLength)
            {
                // Without a site every scene in the library is searched, one letter is not worth that
                return new List<Episode>();
            }

            var episodes = item.SeriesId.HasValue
                ? _episodeService.GetEpisodeBySeries(item.SeriesId.Value)
                : _episodeService.GetEpisodesBySeries(_seriesService.GetAllSeriesPaths().Keys.ToList());

            return episodes.Select(e => new { Episode = e, Text = SearchText(e) })
                           .Where(e => words.All(e.Text.Contains))
                           .OrderByDescending(e => e.Episode.AirDate)
                           .Select(e => e.Episode)
                           .Take(MaximumSearchResults)
                           .ToList();
        }

        private static string SearchText(Episode episode)
        {
            var performers = episode.Actors?.Select(a => a.Name) ?? Enumerable.Empty<string>();

            return string.Join(" ", SceneSuggester.GetWords($"{episode.Title} {string.Join(" ", performers)} {episode.AirDate}"));
        }

        public void RemoveDuplicate(int itemId)
        {
            var item = _itemRepository.Get(itemId);
            var watchFolder = _watchFolderService.Get(item.WatchFolderId);

            if (item.Status != WatchFolderItemStatus.InLibrary || item.Reason != "WatchFolderReasonSameVideo" || !watchFolder.Path.IsParentPath(item.Path))
            {
                throw new NzbDroneClientException(System.Net.HttpStatusCode.BadRequest, "Only files that are already in the library can be removed");
            }

            if (File.Exists(item.Path))
            {
                // The scan can be hours old: check again that the library still has this video before anything is deleted
                var size = new FileInfo(item.Path).Length;
                var hash = _videoHashService.TryComputeHash(item.Path);
                var seriesPaths = _seriesService.GetAllSeriesPaths();
                var kept = hash.IsNullOrWhiteSpace()
                    ? null
                    : _videoHashService.FindDuplicates(hash, item.Path)
                                       .Where(f => f.Size == size)
                                       .Select(f => VideoHashService.GetFullPath(f, seriesPaths))
                                       .FirstOrDefault(p => !p.PathEquals(item.Path) && IsSeparateCopy(item.Path, p, size));

                if (kept == null)
                {
                    throw new NzbDroneClientException(System.Net.HttpStatusCode.Conflict, "The library no longer has this video, so the file is kept. Press Retry to import it");
                }

                _logger.Info("Auto import: removing '{0}', the library has the same video at '{1}'", item.Path, kept);
                _recycleBinProvider.DeleteFile(item.Path);

                if (watchFolder.CleanUpFolders)
                {
                    WatchFolderCleanup.RemoveEmptyFolders(_diskProvider, _logger, watchFolder.Path, Path.GetDirectoryName(item.Path));
                }
            }

            _itemRepository.Delete(itemId);
        }

        /// <summary>
        /// True when the library file is another file with the same content. The same disk can be reachable by two paths
        /// (mounts, links, shares), and then removing "the duplicate" would remove the only copy. So the file is renamed
        /// for a moment: a library file that is really separate stays where it is.
        /// </summary>
        private bool IsSeparateCopy(string path, string libraryPath, long size)
        {
            var renamed = path + CheckExtension;

            File.Move(path, renamed);

            try
            {
                return File.Exists(libraryPath) && !File.Exists(libraryPath + CheckExtension) && new FileInfo(libraryPath).Length == size && HasSameContent(renamed, libraryPath, size);
            }
            catch (IOException ex)
            {
                _logger.Warn(ex, "Auto import: could not compare '{0}' with '{1}', nothing is removed", path, libraryPath);
                return false;
            }
            finally
            {
                File.Move(renamed, path);
            }
        }

        // The hash only covers the start and the end, a copy that is damaged in the middle has the same one
        private static bool HasSameContent(string first, string second, long size)
        {
            using var a = File.OpenRead(first);
            using var b = File.OpenRead(second);
            var bufferA = new byte[CompareBlockSize];
            var bufferB = new byte[CompareBlockSize];
            var step = Math.Max(CompareBlockSize, size / CompareBlocks);

            for (long position = 0; position < size; position += step)
            {
                a.Position = position;
                b.Position = position;

                var read = a.ReadAtLeast(bufferA, CompareBlockSize, false);

                if (b.ReadAtLeast(bufferB, CompareBlockSize, false) != read || !bufferA.AsSpan(0, read).SequenceEqual(bufferB.AsSpan(0, read)))
                {
                    return false;
                }
            }

            return true;
        }

        public WatchFolderItem Approve(int itemId, int? episodeId, bool remember)
        {
            var item = _itemRepository.Get(itemId);
            var watchFolder = _watchFolderService.Get(item.WatchFolderId);
            var chosenId = episodeId ?? item.EpisodeId;

            if (!chosenId.HasValue)
            {
                throw new NzbDroneClientException(System.Net.HttpStatusCode.BadRequest, "Pick a scene first");
            }

            if (!File.Exists(item.Path))
            {
                throw new NzbDroneClientException(System.Net.HttpStatusCode.NotFound, "The file is no longer in the watch folder");
            }

            var episode = _episodeService.GetEpisode(chosenId.Value);
            var series = _seriesService.GetSeries(episode.SeriesId);

            // Quality, languages and media info come from the normal decision; the scene is the one picked
            var decision = _importDecisionMaker.GetImportDecisions(new List<string> { item.Path }, series, null, null, true).FirstOrDefault();
            var localEpisode = decision?.LocalEpisode ?? throw new NzbDroneClientException(System.Net.HttpStatusCode.BadRequest, "The file could not be read");

            localEpisode.Series = series;
            localEpisode.Episodes = new List<Episode> { episode };

            var importMode = watchFolder.ImportMode == WatchFolderImportMode.Copy ? ImportMode.Copy : ImportMode.Move;
            var results = _importApprovedEpisodes.Import(new List<ImportDecision> { new ImportDecision(localEpisode) }, true, null, importMode);
            var imported = results.Any(r => r.Result == ImportResultType.Imported);

            item.LastAttempt = DateTime.UtcNow;
            item.Attempts++;
            item.SeriesId = series.Id;
            item.EpisodeId = episode.Id;
            item.CandidateEpisodeIds = null;
            item.Confidence = 100;
            item.MatchedBy = "Manual";

            if (imported)
            {
                item.Status = WatchFolderItemStatus.Imported;
                item.Reason = "WatchFolderReasonImportedByYou";
                item.Message = $"{series.Title} - {episode.Title}";
            }
            else
            {
                item.Status = WatchFolderItemStatus.Failed;
                item.Reason = "WatchFolderReasonMoveFailed";
                item.Message = string.Join("; ", results.SelectMany(r => r.Errors).Distinct());
            }

            _itemRepository.Update(item);

            if (imported && importMode == ImportMode.Move && watchFolder.CleanUpFolders)
            {
                WatchFolderCleanup.RemoveEmptyFolders(_diskProvider, _logger, watchFolder.Path, Path.GetDirectoryName(item.Path));
            }

            if (imported && remember)
            {
                Learn(watchFolder, item.Path, series.Id);
            }

            return item;
        }

        public List<WatchFolderRule> GetRules()
        {
            return _ruleRepository.All().ToList();
        }

        public void DeleteRule(int id)
        {
            _ruleRepository.Delete(id);
        }

        private void Learn(WatchFolder watchFolder, string filePath, int seriesId)
        {
            var folder = Path.GetDirectoryName(filePath);

            // A rule for the watch folder itself would send every loose file to one site
            if (folder.IsNullOrWhiteSpace() || folder.PathEquals(watchFolder.Path) || !watchFolder.Path.IsParentPath(folder))
            {
                return;
            }

            var existing = _ruleRepository.GetByWatchFolder(watchFolder.Id).FirstOrDefault(r => r.FolderPath.PathEquals(folder));

            if (existing != null)
            {
                existing.SeriesId = seriesId;
                _ruleRepository.Update(existing);
                return;
            }

            _logger.Info("Auto import: files in '{0}' will go to site {1} from now on", folder, seriesId);
            _ruleRepository.Insert(new WatchFolderRule
            {
                WatchFolderId = watchFolder.Id,
                FolderPath = folder,
                SeriesId = seriesId,
                Created = DateTime.UtcNow
            });
        }

        public static List<int> ParseIds(string ids)
        {
            if (ids.IsNullOrWhiteSpace())
            {
                return new List<int>();
            }

            return ids.Split(',', StringSplitOptions.RemoveEmptyEntries)
                      .Select(i => int.TryParse(i, out var id) ? id : 0)
                      .Where(i => i > 0)
                      .ToList();
        }
    }
}

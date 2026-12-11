using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    public class WatchFolderImportService : IExecute<WatchFolderScanCommand>
    {
        // A file changed this recently is most likely still being copied into the folder
        public static readonly TimeSpan SettleTime = TimeSpan.FromMinutes(2);

        // Library can grow (site refresh, new site added), so unmatched files are retried now and then
        public static readonly TimeSpan NoMatchRetry = TimeSpan.FromHours(6);
        public static readonly TimeSpan FailedRetry = TimeSpan.FromHours(1);
        public static readonly TimeSpan KeepImported = TimeSpan.FromDays(30);

        // A site that was just added has no scenes until its first refresh is done
        public static readonly TimeSpan NewSiteRefreshWait = TimeSpan.FromHours(12);

        private static readonly HashSet<string> SkippedFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "@eaDir", "#recycle", "#snapshot", "$RECYCLE.BIN", "System Volume Information", ".Trash", ".Trashes", "lost+found"
        };

        // Left behind by collections and safe to remove together with the folder once the videos are imported
        private static readonly HashSet<string> JunkExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".nfo", ".txt", ".jpg", ".jpeg", ".png", ".gif", ".webp", ".url", ".sfv", ".srr", ".nzb", ".md5", ".sha1", ".db", ".ds_store", ".torrent"
        };

        private readonly IWatchFolderService _watchFolderService;
        private readonly IWatchFolderRepository _watchFolderRepository;
        private readonly IWatchFolderItemRepository _itemRepository;
        private readonly IWatchFolderSeriesResolver _seriesResolver;
        private readonly IWatchFolderSiteAdder _siteAdder;
        private readonly IMakeImportDecision _importDecisionMaker;
        private readonly IImportApprovedEpisodes _importApprovedEpisodes;
        private readonly IDiskScanService _diskScanService;
        private readonly IDiskProvider _diskProvider;
        private readonly Logger _logger;

        public WatchFolderImportService(IWatchFolderService watchFolderService,
                                        IWatchFolderRepository watchFolderRepository,
                                        IWatchFolderItemRepository itemRepository,
                                        IWatchFolderSeriesResolver seriesResolver,
                                        IWatchFolderSiteAdder siteAdder,
                                        IMakeImportDecision importDecisionMaker,
                                        IImportApprovedEpisodes importApprovedEpisodes,
                                        IDiskScanService diskScanService,
                                        IDiskProvider diskProvider,
                                        Logger logger)
        {
            _watchFolderService = watchFolderService;
            _watchFolderRepository = watchFolderRepository;
            _itemRepository = itemRepository;
            _seriesResolver = seriesResolver;
            _siteAdder = siteAdder;
            _importDecisionMaker = importDecisionMaker;
            _importApprovedEpisodes = importApprovedEpisodes;
            _diskScanService = diskScanService;
            _diskProvider = diskProvider;
            _logger = logger;
        }

        public void Execute(WatchFolderScanCommand message)
        {
            _siteAdder.StartScan();

            foreach (var watchFolder in _watchFolderService.All().Where(w => w.Enabled))
            {
                try
                {
                    Scan(watchFolder, message.Force);
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Watch folder scan of '{0}' failed", watchFolder.Path);
                    SaveScanState(watchFolder, "WatchFolderScanFailed", ex.Message);
                }
            }
        }

        public void Scan(WatchFolder watchFolder, bool force)
        {
            var access = _watchFolderService.CheckAccess(watchFolder);
            var conflict = _watchFolderService.GetPathConflict(watchFolder.Path, watchFolder.Id);

            if (conflict != null)
            {
                // A root folder added later can make an existing watch folder dangerous to import from
                _logger.Warn("Skipping watch folder '{0}': {1}", watchFolder.Path, conflict);
                SaveScanState(watchFolder, conflict, null);
                return;
            }

            if (access.Problem != null)
            {
                _logger.Warn("Skipping watch folder '{0}': {1}", watchFolder.Path, access.Problem);
                SaveScanState(watchFolder, access.Problem, watchFolder.Path);
                return;
            }

            var unreadable = new List<string>();
            var files = FindVideoFiles(watchFolder.Path, unreadable);
            var comparer = OsInfo.IsWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var known = _itemRepository.GetByWatchFolder(watchFolder.Id)
                                       .GroupBy(i => i.Path, comparer)
                                       .ToDictionary(g => g.Key, g => g.First(), comparer);
            var seen = new HashSet<string>(comparer);
            var importedFolders = new HashSet<string>(comparer);
            var now = DateTime.UtcNow;

            _logger.Debug("Watch folder '{0}': {1} video files", watchFolder.Path, files.Count);

            foreach (var file in files)
            {
                seen.Add(file);
                known.TryGetValue(file, out var item);

                var processed = ProcessFile(watchFolder, file, item, force, now);

                if (processed == null)
                {
                    continue;
                }

                if (processed.Status == WatchFolderItemStatus.Imported && watchFolder.ImportMode == WatchFolderImportMode.Move)
                {
                    importedFolders.Add(Path.GetDirectoryName(file));
                }

                if (processed.Id == 0)
                {
                    _itemRepository.Insert(processed);
                }
                else
                {
                    _itemRepository.Update(processed);
                }
            }

            // Files that are gone (moved by us, or removed by someone else)
            var stale = known.Values
                             .Where(i => !seen.Contains(i.Path))
                             .Where(i => i.Status != WatchFolderItemStatus.Imported || i.LastAttempt < now - KeepImported)
                             .Select(i => i.Id)
                             .ToList();

            if (stale.Any())
            {
                _itemRepository.DeleteMany(stale);
            }

            if (watchFolder.CleanUpFolders)
            {
                foreach (var folder in importedFolders)
                {
                    RemoveEmptyFolders(watchFolder.Path, folder);
                }
            }

            if (unreadable.Any())
            {
                var detail = string.Join(", ", unreadable.Take(5));

                if (unreadable.Count > 5)
                {
                    detail += $" (+{unreadable.Count - 5})";
                }

                SaveScanState(watchFolder, "WatchFolderSubfoldersNotReadable", detail);
            }
            else
            {
                SaveScanState(watchFolder, null, null);
            }
        }

        private WatchFolderItem ProcessFile(WatchFolder watchFolder, string file, WatchFolderItem item, bool force, DateTime now)
        {
            long size;
            DateTime lastWrite;

            try
            {
                var info = new FileInfo(file);
                size = info.Length;
                lastWrite = info.LastWriteTimeUtc;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return Record(item, watchFolder, file, 0, DateTime.MinValue, now, WatchFolderItemStatus.Failed, "WatchFolderReasonAccessDenied", ex.Message);
            }

            var unchanged = item != null && item.Size == size && item.LastWriteTime == lastWrite;

            if (unchanged && !force)
            {
                switch (item.Status)
                {
                    case WatchFolderItemStatus.Imported:
                    case WatchFolderItemStatus.NeedsReview:
                        return null;
                    case WatchFolderItemStatus.Preview:
                        // Dry run switched off: do it for real now
                        if (watchFolder.DryRun && item.LastAttempt > now - NoMatchRetry)
                        {
                            return null;
                        }

                        break;
                    case WatchFolderItemStatus.NoMatch:
                    case WatchFolderItemStatus.Rejected:
                        if (item.LastAttempt > now - NoMatchRetry)
                        {
                            return null;
                        }

                        break;
                    case WatchFolderItemStatus.Failed:
                        if (item.LastAttempt > now - FailedRetry)
                        {
                            return null;
                        }

                        break;
                }
            }
            else if (unchanged && item.Status == WatchFolderItemStatus.Imported)
            {
                // Copy mode leaves the file behind: never import it twice, not even on a forced scan
                return null;
            }

            if (lastWrite > now - SettleTime)
            {
                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Waiting, "WatchFolderReasonStillWriting", null, countAttempt: false);
            }

            // Copies often keep the original date, so the date alone does not prove the file is complete:
            // the size has to be the same as at an earlier scan.
            if (!unchanged || item.LastAttempt >= now)
            {
                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Waiting, "WatchFolderReasonCheckingSize", null, countAttempt: false);
            }

            if (_diskProvider.IsFileLocked(file))
            {
                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Waiting, "WatchFolderReasonFileLocked", null, countAttempt: false);
            }

            try
            {
                var match = _seriesResolver.Resolve(watchFolder, file);

                if (match.Series == null && watchFolder.AutoAddSites)
                {
                    var added = _siteAdder.TryAddSite(watchFolder, file, match.SuggestedSites, watchFolder.DryRun);

                    if (added != null && watchFolder.DryRun && added.Series.Id == 0)
                    {
                        return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Preview, "WatchFolderReasonWouldAddSite", added.Series.Title);
                    }

                    if (added != null && added.Series.Id > 0 && added.IsNew)
                    {
                        var waiting = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Waiting, "WatchFolderReasonSiteAdded", added.Series.Title, countAttempt: false);
                        waiting.SeriesId = added.Series.Id;
                        waiting.MatchedBy = $"AutoAdded:{added.FoundBy}";

                        return waiting;
                    }

                    if (added != null)
                    {
                        // Already in the library under another name
                        match.Series = added.Series;
                        match.MatchedBy = $"AutoAdded:{added.FoundBy}";
                    }
                }

                if (match.Series == null)
                {
                    return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.NoMatch, "WatchFolderReasonNoSiteMatch", string.Join(", ", match.Tried));
                }

                if (match.Series.LastInfoSync == null && match.Series.Added > now - NewSiteRefreshWait)
                {
                    // Scenes of a site that was just added are still being fetched
                    var waiting = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Waiting, "WatchFolderReasonSiteAdded", match.Series.Title, countAttempt: false);
                    waiting.SeriesId = match.Series.Id;
                    waiting.MatchedBy = match.MatchedBy;

                    return waiting;
                }

                var record = Evaluate(watchFolder, file, item, size, lastWrite, now, match);
                record.SeriesId = match.Series.Id;
                record.MatchedBy = match.MatchedBy;

                return record;
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.Warn(ex, "No permission to import '{0}'", file);
                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Failed, "WatchFolderReasonAccessDenied", ex.Message);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Failed to import '{0}' from watch folder", file);
                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Failed, "WatchFolderReasonImportFailed", ex.Message);
            }
        }

        private WatchFolderItem Evaluate(WatchFolder watchFolder, string file, WatchFolderItem item, long size, DateTime lastWrite, DateTime now, WatchFolderMatch match)
        {
            var decision = _importDecisionMaker.GetImportDecisions(new List<string> { file }, match.Series, null, null, true).FirstOrDefault();

            if (decision == null)
            {
                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Rejected, "WatchFolderReasonRejected", null);
            }

            var localEpisode = decision.LocalEpisode;
            var episodes = localEpisode.Episodes ?? new List<Episode>();
            var confidence = WatchFolderConfidence.Score(match.MatchedBy, localEpisode.EpisodeMatchedBy);
            var keepsBetterVersion = false;

            if (!decision.Approved && episodes.Any() && IsBetterVersion(decision))
            {
                // Same scene already in the library, but this file is bigger at the same or a higher resolution
                decision = new ImportDecision(localEpisode);
                keepsBetterVersion = true;
            }

            if (!decision.Approved)
            {
                var candidates = localEpisode.CandidateEpisodes ?? new List<Episode>();

                if (!episodes.Any() && candidates.Any())
                {
                    // Several scenes fit equally well: let the user pick
                    var pick = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.NeedsReview, "WatchFolderReasonPickScene", null);
                    pick.CandidateEpisodeIds = JoinIds(candidates);

                    return pick;
                }

                var reasons = decision.Rejections.Select(r => r.Message)
                                      .Where(m => m.IsNotNullOrWhiteSpace())
                                      .Distinct()
                                      .ToList();

                var rejected = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Rejected, "WatchFolderReasonRejected", reasons.Any() ? string.Join("; ", reasons) : null);
                rejected.EpisodeId = episodes.FirstOrDefault()?.Id;
                rejected.Confidence = episodes.Any() ? confidence : null;

                return rejected;
            }

            var sceneTitle = string.Join(", ", episodes.Select(e => e.Title));

            if (confidence < watchFolder.MinimumConfidence)
            {
                var review = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.NeedsReview, "WatchFolderReasonLowConfidence", $"{match.Series.Title} - {sceneTitle}");
                review.Confidence = confidence;
                review.EpisodeId = episodes.FirstOrDefault()?.Id;
                review.CandidateEpisodeIds = JoinIds(episodes.Concat(localEpisode.CandidateEpisodes ?? new List<Episode>()));

                return review;
            }

            if (watchFolder.DryRun)
            {
                var preview = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Preview, keepsBetterVersion ? "WatchFolderReasonWouldReplace" : "WatchFolderReasonWouldImport", $"{match.Series.Title} - {sceneTitle}");
                preview.Confidence = confidence;
                preview.EpisodeId = episodes.FirstOrDefault()?.Id;

                return preview;
            }

            var importMode = watchFolder.ImportMode == WatchFolderImportMode.Copy ? ImportMode.Copy : ImportMode.Move;
            var results = _importApprovedEpisodes.Import(new List<ImportDecision> { decision }, true, null, importMode);
            var imported = results.FirstOrDefault(r => r.Result == ImportResultType.Imported);

            if (imported == null)
            {
                var errors = results.SelectMany(r => r.Errors).Where(m => m.IsNotNullOrWhiteSpace()).Distinct().ToList();

                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Rejected, "WatchFolderReasonRejected", errors.Any() ? string.Join("; ", errors) : null);
            }

            var record = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Imported, keepsBetterVersion ? "WatchFolderReasonReplaced" : "WatchFolderReasonImported", $"{match.Series.Title} - {sceneTitle}");
            record.Confidence = confidence;
            record.EpisodeId = episodes.FirstOrDefault()?.Id;

            return record;
        }

        public static bool IsBetterVersion(ImportDecision decision)
        {
            var upgradeOnly = decision.Rejections.All(r => r.Reason == ImportRejectionReason.NotQualityUpgrade ||
                                                           r.Reason == ImportRejectionReason.NotRevisionUpgrade);

            if (!upgradeOnly)
            {
                return false;
            }

            var localEpisode = decision.LocalEpisode;
            var existing = localEpisode.Episodes.Where(e => e.EpisodeFileId > 0 && e.EpisodeFile?.Value != null)
                                       .Select(e => e.EpisodeFile.Value)
                                       .ToList();

            if (!existing.Any() || localEpisode.Size <= 0)
            {
                return false;
            }

            var newResolution = localEpisode.Quality?.Quality?.Resolution ?? 0;

            // Same rule as duplicate clean-up: the biggest file wins, but never trade down in resolution
            return existing.All(f => newResolution >= (f.Quality?.Quality?.Resolution ?? 0) && localEpisode.Size > f.Size);
        }

        private static string JoinIds(IEnumerable<Episode> episodes)
        {
            var ids = episodes.Where(e => e != null && e.Id > 0).Select(e => e.Id).Distinct().Take(25).ToList();

            return ids.Any() ? string.Join(",", ids) : null;
        }

        private static WatchFolderItem Record(WatchFolderItem item,
                                              WatchFolder watchFolder,
                                              string file,
                                              long size,
                                              DateTime lastWrite,
                                              DateTime now,
                                              WatchFolderItemStatus status,
                                              string reason,
                                              string message,
                                              bool countAttempt = true)
        {
            item ??= new WatchFolderItem
            {
                WatchFolderId = watchFolder.Id,
                Path = file,
                FirstSeen = now
            };

            item.Size = size;
            item.LastWriteTime = lastWrite;
            item.Status = status;
            item.Reason = reason;
            item.Message = message?.Length > 2000 ? message.Substring(0, 2000) : message;
            item.LastAttempt = now;
            item.SeriesId = null;
            item.MatchedBy = null;
            item.Confidence = null;
            item.EpisodeId = null;
            item.CandidateEpisodeIds = null;

            if (countAttempt)
            {
                item.Attempts++;
            }

            return item;
        }

        private List<string> FindVideoFiles(string root, List<string> unreadable)
        {
            var files = new List<string>();
            var pending = new Stack<string>();
            pending.Push(root);

            while (pending.Count > 0)
            {
                var directory = pending.Pop();

                try
                {
                    files.AddRange(Directory.EnumerateFiles(directory)
                                            .Where(f => MediaFileExtensions.Extensions.Contains(Path.GetExtension(f))));

                    foreach (var subFolder in Directory.EnumerateDirectories(directory))
                    {
                        var name = Path.GetFileName(subFolder);

                        if (name.StartsWith(".") || SkippedFolderNames.Contains(name))
                        {
                            continue;
                        }

                        // Symlinked folders can loop back into the tree
                        if (new DirectoryInfo(subFolder).LinkTarget != null)
                        {
                            continue;
                        }

                        pending.Push(subFolder);
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
                {
                    _logger.Debug(ex, "Cannot read watch folder subfolder '{0}'", directory);
                    unreadable.Add(directory);
                }
            }

            // Drops samples, extras and other folders the regular disk scan also ignores
            return _diskScanService.FilterPaths(root, files)
                                   .Where(f => !Path.GetFileName(f).StartsWith("._"))
                                   .ToList();
        }

        private void RemoveEmptyFolders(string root, string folder)
        {
            var current = folder;

            while (current.IsNotNullOrWhiteSpace() && root.IsParentPath(current))
            {
                try
                {
                    if (!Directory.Exists(current))
                    {
                        current = Path.GetDirectoryName(current);
                        continue;
                    }

                    if (Directory.EnumerateDirectories(current).Any())
                    {
                        return;
                    }

                    var leftovers = Directory.EnumerateFiles(current).ToList();

                    if (leftovers.Any(f => !JunkExtensions.Contains(Path.GetExtension(f)) && !Path.GetFileName(f).Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)))
                    {
                        return;
                    }

                    if (leftovers.Sum(f => new FileInfo(f).Length) > 50L * 1024 * 1024)
                    {
                        return;
                    }

                    _logger.Debug("Removing emptied watch folder subfolder '{0}'", current);
                    _diskProvider.DeleteFolder(current, true);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    _logger.Debug(ex, "Could not remove '{0}'", current);
                    return;
                }

                current = Path.GetDirectoryName(current);
            }
        }

        private void SaveScanState(WatchFolder watchFolder, string error, string detail)
        {
            watchFolder.LastScan = DateTime.UtcNow;
            watchFolder.LastScanError = error;
            watchFolder.LastScanDetail = detail;
            _watchFolderRepository.SetFields(watchFolder, w => w.LastScan, w => w.LastScanError, w => w.LastScanDetail);
        }
    }
}

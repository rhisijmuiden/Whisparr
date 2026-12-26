using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentValidation;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    public class WatchFolderImportService : IExecute<WatchFolderScanCommand>
    {
        // After this many attempts a file is only looked at once a day
        public const int AttemptsBeforeLongRetry = 8;

        // A file changed this recently is most likely still being copied into the folder
        public static readonly TimeSpan SettleTime = TimeSpan.FromMinutes(2);

        // Library can grow (site refresh, new site added), so unmatched files are retried now and then
        public static readonly TimeSpan NoMatchRetry = TimeSpan.FromHours(6);
        public static readonly TimeSpan LongRetry = TimeSpan.FromDays(1);
        public static readonly TimeSpan FailedRetry = TimeSpan.FromHours(1);
        public static readonly TimeSpan KeepImported = TimeSpan.FromDays(30);

        // A site that was just added has no scenes until its first refresh is done
        public static readonly TimeSpan NewSiteRefreshWait = TimeSpan.FromHours(12);

        private static readonly HashSet<string> SkippedFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "@eaDir", "#recycle", "#snapshot", "$RECYCLE.BIN", "System Volume Information", ".Trash", ".Trashes", "lost+found"
        };

        private readonly IWatchFolderService _watchFolderService;
        private readonly IWatchFolderRepository _watchFolderRepository;
        private readonly IWatchFolderItemRepository _itemRepository;
        private readonly IWatchFolderSeriesResolver _seriesResolver;
        private readonly IWatchFolderSiteAdder _siteAdder;
        private readonly IMakeImportDecision _importDecisionMaker;
        private readonly IImportApprovedEpisodes _importApprovedEpisodes;
        private readonly IEpisodeService _episodeService;
        private readonly IVideoHashService _videoHashService;
        private readonly IMovieMatchService _movieMatchService;
        private readonly IMovieService _movieService;
        private readonly ISeriesService _seriesService;
        private readonly IConfigService _configService;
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
                                        IEpisodeService episodeService,
                                        IVideoHashService videoHashService,
                                        IMovieMatchService movieMatchService,
                                        IMovieService movieService,
                                        ISeriesService seriesService,
                                        IConfigService configService,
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
            _episodeService = episodeService;
            _videoHashService = videoHashService;
            _movieMatchService = movieMatchService;
            _movieService = movieService;
            _seriesService = seriesService;
            _configService = configService;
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
                    WatchFolderCleanup.RemoveEmptyFolders(_diskProvider, _logger, watchFolder.Path, folder);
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
                        return null;
                    case WatchFolderItemStatus.NeedsReview:
                    case WatchFolderItemStatus.InLibrary:
                        // Changes when the site gets new scenes or the library file is removed, so look again now and then
                        if (item.LastAttempt > now - LongRetry)
                        {
                            return null;
                        }

                        break;
                    case WatchFolderItemStatus.Preview:
                        // Dry run switched off: do it for real now
                        if (watchFolder.DryRun && item.LastAttempt > now - NoMatchRetry)
                        {
                            return null;
                        }

                        break;
                    case WatchFolderItemStatus.NoMatch:
                    case WatchFolderItemStatus.Rejected:
                        if (item.LastAttempt > now - (item.Attempts >= AttemptsBeforeLongRetry ? LongRetry : NoMatchRetry))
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

                WatchFolderSiteAddResult siteProblem = null;
                MovieMatch movieMatch = null;

                if (match.Series == null && watchFolder.ImportMovies)
                {
                    // No site or scene of the library fits. Look for a movie before a site is added,
                    // otherwise every movie file would first add its studio with all of its scenes.
                    movieMatch = FindInLibrary(file, size) == null ? _movieMatchService.MatchAnywhere(file, watchFolder.Path) : null;

                    if (movieMatch?.Match != null)
                    {
                        return ImportMovie(watchFolder, file, item, size, lastWrite, now, movieMatch);
                    }
                }

                if (match.Series == null && watchFolder.AutoAddSites)
                {
                    var added = _siteAdder.TryAddSite(watchFolder, file, match.SuggestedSites, watchFolder.DryRun);

                    if (added != null && added.Series == null)
                    {
                        siteProblem = added;
                        added = null;
                    }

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
                    return RecordNoSite(item, watchFolder, file, size, lastWrite, now, match, siteProblem, movieMatch);
                }

                if (!match.Series.MoviesOnly && match.Series.LastInfoSync == null && match.Series.Added > now - NewSiteRefreshWait)
                {
                    // Scenes of a site that was just added are still being fetched
                    var waiting = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Waiting, "WatchFolderReasonSiteAdded", match.Series.Title, countAttempt: false);
                    waiting.SeriesId = match.Series.Id;
                    waiting.MatchedBy = match.MatchedBy;

                    return waiting;
                }

                var record = Evaluate(watchFolder, file, item, size, lastWrite, now, match, movieMatch);

                if (record.MatchedBy == null)
                {
                    record.SeriesId = match.Series.Id;
                    record.MatchedBy = match.MatchedBy;
                }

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

        private WatchFolderItem RecordNoSite(WatchFolderItem item, WatchFolder watchFolder, string file, long size, DateTime lastWrite, DateTime now, WatchFolderMatch match, WatchFolderSiteAddResult siteProblem, MovieMatch movieMatch)
        {
            if (FindInLibrary(file, size) is { } known)
            {
                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.InLibrary, "WatchFolderReasonSameVideo", known.RelativePath);
            }

            if (RecordUnsureMovie(item, watchFolder, file, size, lastWrite, now, movieMatch) is { } movieRecord)
            {
                return movieRecord;
            }

            if (siteProblem != null)
            {
                return RecordSiteProblem(item, watchFolder, file, size, lastWrite, now, siteProblem);
            }

            if (match.HashLookupError != null)
            {
                // The file may well be known, so try again soon instead of calling it unknown
                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Failed, "WatchFolderReasonHashLookupFailed", match.HashLookupError);
            }

            // One step per line, folder names can hold any other separator
            return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.NoMatch, "WatchFolderReasonNoSiteMatch", string.Join("\n", match.Tried));
        }

        private WatchFolderItem Evaluate(WatchFolder watchFolder, string file, WatchFolderItem item, long size, DateTime lastWrite, DateTime now, WatchFolderMatch match, MovieMatch movieMatch)
        {
            var decision = _importDecisionMaker.GetImportDecisions(new List<string> { file }, match.Series, null, null, true).FirstOrDefault();

            if (decision == null)
            {
                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.InLibrary, "WatchFolderReasonKnownFile", null);
            }

            var localEpisode = decision.LocalEpisode;
            var episodes = localEpisode.Episodes ?? new List<Episode>();
            var confidence = WatchFolderConfidence.Score(match.MatchedBy, localEpisode.EpisodeMatchedBy);

            if (!decision.Approved && !episodes.Any() && decision.Rejections.Any(r => r.Reason == ImportRejectionReason.InvalidSeasonOrEpisode))
            {
                return RecordUnknownScene(item, watchFolder, file, size, lastWrite, now, match, localEpisode, movieMatch);
            }

            return ImportDecided(watchFolder, file, item, size, lastWrite, now, decision, match.Series, confidence);
        }

        private WatchFolderItem ImportDecided(WatchFolder watchFolder, string file, WatchFolderItem item, long size, DateTime lastWrite, DateTime now, ImportDecision decision, Series series, int confidence)
        {
            var localEpisode = decision.LocalEpisode;
            var episodes = localEpisode.Episodes ?? new List<Episode>();
            var keepsBetterVersion = false;

            if (!decision.Approved && episodes.Any() && IsBetterVersion(decision))
            {
                // Same scene already in the library, but this file is bigger at the same or a higher resolution
                decision = new ImportDecision(localEpisode);
                keepsBetterVersion = true;
            }

            if (!decision.Approved)
            {
                var explanation = WatchFolderRejection.Explain(decision);
                var rejected = Record(item, watchFolder, file, size, lastWrite, now, explanation.Status, explanation.Reason, explanation.Detail);
                rejected.EpisodeId = episodes.FirstOrDefault()?.Id;
                rejected.Confidence = episodes.Any() ? confidence : null;

                return rejected;
            }

            var sceneTitle = string.Join(", ", episodes.Select(e => e.Title));

            if (WatchFolderConfidence.IsUncertainScene(localEpisode.EpisodeMatchedBy) && episodes.Any(e => e.EpisodeFileId > 0))
            {
                // Importing would delete the file the library has now, so a likely match is not enough
                var replace = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.NeedsReview, "WatchFolderReasonReplaceUnsure", $"{series.Title} - {sceneTitle}");
                replace.Confidence = confidence;
                replace.EpisodeId = episodes.First().Id;

                return replace;
            }

            if (confidence < watchFolder.MinimumConfidence)
            {
                var review = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.NeedsReview, "WatchFolderReasonLowConfidence", $"{series.Title} - {sceneTitle}");
                review.Confidence = confidence;
                review.EpisodeId = episodes.FirstOrDefault()?.Id;
                review.CandidateEpisodeIds = JoinIds(episodes.Concat(localEpisode.CandidateEpisodes ?? new List<Episode>()));

                return review;
            }

            if (watchFolder.DryRun)
            {
                var preview = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Preview, keepsBetterVersion ? "WatchFolderReasonWouldReplace" : "WatchFolderReasonWouldImport", $"{series.Title} - {sceneTitle}");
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

                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Failed, "WatchFolderReasonMoveFailed", errors.Any() ? string.Join("; ", errors) : null);
            }

            var record = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Imported, keepsBetterVersion ? "WatchFolderReasonReplaced" : "WatchFolderReasonImported", $"{series.Title} - {sceneTitle}");
            record.Confidence = confidence;
            record.EpisodeId = episodes.FirstOrDefault()?.Id;

            return record;
        }

        // The import decision only looks for the same video once the scene is known
        private EpisodeFile FindInLibrary(string file, long size)
        {
            if (!_configService.RejectDuplicateVideos)
            {
                return null;
            }

            var hash = _videoHashService.TryComputeHash(file);

            return hash.IsNullOrWhiteSpace() ? null : _videoHashService.FindDuplicates(hash, file)?.FirstOrDefault(f => f.Size == size);
        }

        // The site is known, the scene is not: say why, and offer the scenes it could be
        private WatchFolderItem RecordUnknownScene(WatchFolderItem item, WatchFolder watchFolder, string file, long size, DateTime lastWrite, DateTime now, WatchFolderMatch match, LocalEpisode localEpisode, MovieMatch movieMatch)
        {
            if (FindInLibrary(file, size) is { } known)
            {
                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.InLibrary, "WatchFolderReasonSameVideo", known.RelativePath);
            }

            if (watchFolder.ImportMovies)
            {
                movieMatch ??= _movieMatchService.MatchAnywhere(file, watchFolder.Path);

                if (movieMatch?.Match != null)
                {
                    return ImportMovie(watchFolder, file, item, size, lastWrite, now, movieMatch);
                }
            }

            var runTime = localEpisode.MediaInfo?.RunTime;
            var videoLength = runTime > TimeSpan.Zero ? $"This video: {Math.Round(runTime.Value.TotalMinutes)} min" : null;
            var candidates = localEpisode.CandidateEpisodes ?? new List<Episode>();

            if (candidates.Any())
            {
                // Several scenes fit equally well: let the user pick. The length of the video can point at one of them.
                var pick = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.NeedsReview, "WatchFolderReasonPickScene", videoLength);
                pick.EpisodeId = SceneSuggester.FindByRunTime(candidates, runTime)?.Id;
                pick.CandidateEpisodeIds = JoinIds(SceneSuggester.OrderByRunTime(candidates, runTime));

                return pick;
            }

            var scenes = _episodeService.GetEpisodeBySeries(match.Series.Id).Scenes();

            if (!scenes.Any())
            {
                if (RecordUnsureMovie(item, watchFolder, file, size, lastWrite, now, movieMatch) is { } movieRecord)
                {
                    return movieRecord;
                }

                if (match.Series.MoviesOnly && watchFolder.AutoAddSites && AddScenes(item, watchFolder, file, size, lastWrite, now, match.Series) is { } addedRecord)
                {
                    return addedRecord;
                }

                return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Rejected, "WatchFolderReasonSiteHasNoScenes", match.Series.Title);
            }

            var suggestions = SceneSuggester.Suggest(scenes, match.Series.Title, runTime, Path.GetFileNameWithoutExtension(file), Path.GetFileName(Path.GetDirectoryName(file)));

            if (suggestions.Any())
            {
                var review = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.NeedsReview, "WatchFolderReasonClosestScenes", videoLength);
                review.CandidateEpisodeIds = JoinIds(MoviesInLibrary(movieMatch).Concat(suggestions));

                return review;
            }

            if (RecordUnsureMovie(item, watchFolder, file, size, lastWrite, now, movieMatch) is { } unsureMovie)
            {
                return unsureMovie;
            }

            return Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Rejected, "WatchFolderReasonSceneNotFound", $"{match.Series.Title} ({scenes.Count} scenes)");
        }

        private WatchFolderItem RecordSiteProblem(WatchFolderItem item, WatchFolder watchFolder, string file, long size, DateTime lastWrite, DateTime now, WatchFolderSiteAddResult siteProblem)
        {
            // At the limit the next scan goes on where this one stopped
            return siteProblem.Problem == "WatchFolderReasonSiteLimit"
                ? Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Waiting, siteProblem.Problem, siteProblem.ProblemDetail, countAttempt: false)
                : Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Failed, siteProblem.Problem, siteProblem.ProblemDetail);
        }

        // A scene of a studio that was only there for its movies: add it as a site, like a site that is not in the library at all
        private WatchFolderItem AddScenes(WatchFolderItem item, WatchFolder watchFolder, string file, long size, DateTime lastWrite, DateTime now, Series studio)
        {
            var added = _siteAdder.TryAddScenes(watchFolder, studio, watchFolder.DryRun);

            if (added?.Problem != null)
            {
                return RecordSiteProblem(item, watchFolder, file, size, lastWrite, now, added);
            }

            if (added?.Series == null)
            {
                return null;
            }

            return watchFolder.DryRun
                ? Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Preview, "WatchFolderReasonWouldAddSite", studio.Title)
                : Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Waiting, "WatchFolderReasonSiteAdded", studio.Title, countAttempt: false);
        }

        private WatchFolderItem ImportMovie(WatchFolder watchFolder, string file, WatchFolderItem item, long size, DateTime lastWrite, DateTime now, MovieMatch movieMatch)
        {
            var candidate = movieMatch.Match;
            var movie = candidate.Movie;
            var isNew = movie == null;
            var confidence = WatchFolderConfidence.SceneScore(movieMatch.MatchedBy);

            if (isNew)
            {
                if (confidence < watchFolder.MinimumConfidence)
                {
                    return RecordMovie(Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.NeedsReview, "WatchFolderReasonMovieUnsure", candidate.ToString()), null, movieMatch, confidence);
                }

                if (watchFolder.DryRun)
                {
                    return RecordMovie(Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Preview, "WatchFolderReasonWouldAddMovie", candidate.ToString()), null, movieMatch, confidence);
                }

                try
                {
                    // Monitored once the file is in, so a file that is refused doesn't start a download of the movie
                    movie = _movieService.AddMovie(candidate.Info, _siteAdder.GetMovieOptions(watchFolder));
                }
                catch (Exception ex) when (ex is NzbDroneClientException || ex is ValidationException)
                {
                    _logger.Warn("Auto import: movie {0} could not be added: {1}", candidate, ex.Message);

                    return RecordMovie(Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Failed, "WatchFolderReasonMovieAddFailed", $"{candidate}: {ex.Message}"), null, movieMatch, confidence);
                }
            }

            var studio = _seriesService.GetSeries(movie.SeriesId);
            var decision = _importDecisionMaker.GetImportDecisions(new List<string> { file }, studio, null, null, true).FirstOrDefault();

            if (decision == null)
            {
                return RecordMovie(Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.InLibrary, "WatchFolderReasonKnownFile", null), movie, movieMatch, confidence);
            }

            var localEpisode = decision.LocalEpisode;

            if (localEpisode.Episodes == null || localEpisode.Episodes.Count != 1 || localEpisode.Episodes[0].Id != movie.Id)
            {
                // Found by its hash or folder: quality and media info are right, only the movie still has to be filled in
                localEpisode.Series = studio;
                localEpisode.Episodes = new List<Episode> { movie };
                localEpisode.FileEpisodeInfo ??= MovieRelease.CreateInfo(Path.GetFileNameWithoutExtension(file), movie, studio);
                localEpisode.EpisodeMatchedBy = movieMatch.MatchedBy;
                decision = _importDecisionMaker.GetDecision(localEpisode, null);
            }

            var record = RecordMovie(ImportDecided(watchFolder, file, item, size, lastWrite, now, decision, studio, confidence), movie, movieMatch, confidence);

            if (isNew && record.Status == WatchFolderItemStatus.Imported)
            {
                _movieService.SetMonitored(movie.Id, true);
            }

            return record;
        }

        private static WatchFolderItem RecordMovie(WatchFolderItem record, Episode movie, MovieMatch movieMatch, int confidence)
        {
            record.SeriesId = movie?.SeriesId;
            record.EpisodeId = movie?.Id;
            record.MatchedBy = movieMatch.MatchedBy;
            record.Confidence = confidence;

            return record;
        }

        private static List<Episode> MoviesInLibrary(MovieMatch movieMatch)
        {
            return movieMatch?.Candidates.Where(c => c.Movie != null).Select(c => c.Movie).ToList() ?? new List<Episode>();
        }

        // It looks like a movie, but which one is not certain
        private WatchFolderItem RecordUnsureMovie(WatchFolderItem item, WatchFolder watchFolder, string file, long size, DateTime lastWrite, DateTime now, MovieMatch movieMatch)
        {
            if (movieMatch == null)
            {
                return null;
            }

            if (movieMatch.Candidates.Any())
            {
                var review = Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.NeedsReview, "WatchFolderReasonMovieUnsure", string.Join("\n", movieMatch.Candidates));
                review.CandidateEpisodeIds = JoinIds(MoviesInLibrary(movieMatch));

                return review;
            }

            return movieMatch.LookupError == null
                ? null
                : Record(item, watchFolder, file, size, lastWrite, now, WatchFolderItemStatus.Failed, "WatchFolderReasonMovieLookupFailed", movieMatch.LookupError);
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

        private WatchFolderItem Record(WatchFolderItem item,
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

            if (item.Reason != reason && status is not (WatchFolderItemStatus.Imported or WatchFolderItemStatus.Waiting or WatchFolderItemStatus.Preview))
            {
                _logger.Info("Auto import: '{0}' not imported: {1} {2}", file, reason, message?.Replace('\n', ' '));
            }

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

        private void SaveScanState(WatchFolder watchFolder, string error, string detail)
        {
            watchFolder.LastScan = DateTime.UtcNow;
            watchFolder.LastScanError = error;
            watchFolder.LastScanDetail = detail;
            _watchFolderRepository.SetFields(watchFolder, w => w.LastScan, w => w.LastScanError, w => w.LastScanDetail);
        }
    }
}

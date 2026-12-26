using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentValidation;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    public class WatchFolderSiteAddResult
    {
        public Series Series { get; set; }

        // The file or folder name the site was found by
        public string FoundBy { get; set; }

        // False when the site turned out to be in the library already (under another name)
        public bool IsNew { get; set; }

        // Set instead of Series when a site could not be looked up or added: a reason the user can act on
        public string Problem { get; set; }
        public string ProblemDetail { get; set; }
    }

    public interface IWatchFolderSiteAdder
    {
        /// <summary>
        /// Looks up the site of a file that matched nothing in the library and adds it.
        /// Returns null when no site with exactly that name exists in the metadata source, and a result
        /// without a series but with a problem when the lookup or adding the site failed.
        /// </summary>
        WatchFolderSiteAddResult TryAddSite(WatchFolder watchFolder, string filePath, IEnumerable<string> extraCandidates = null, bool dryRun = false);

        /// <summary>A studio that was only there for its movies becomes a site with scenes.</summary>
        WatchFolderSiteAddResult TryAddScenes(WatchFolder watchFolder, Series studio, bool dryRun = false);

        void StartScan();

        /// <summary>Where the studio of a new movie goes: the same place as a new site.</summary>
        AddMovieOptions GetMovieOptions(WatchFolder watchFolder);
    }

    /// <summary>
    /// Adds sites to the library for files in a watch folder that belong to a site that is not there yet.
    /// Only a site whose name is exactly the release name or folder name is added, so an unrelated
    /// folder ("Downloads", "New folder") never pulls in a random site.
    /// </summary>
    public class WatchFolderSiteAdder : IWatchFolderSiteAdder
    {
        public const int MaxSitesPerScan = 25;
        private const int MinimumNameLength = 3;

        private static readonly TimeSpan NotFoundRetry = TimeSpan.FromHours(6);
        private static readonly TimeSpan ErrorRetry = TimeSpan.FromMinutes(30);

        // Folder names that are never a site, whatever the metadata source says
        private static readonly HashSet<string> GenericNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "new", "newfolder", "downloads", "download", "complete", "completed", "incomplete", "import", "autoimport",
            "temp", "tmp", "misc", "other", "unsorted", "sorted", "movies", "videos", "video", "media", "porn", "xxx",
            "whisparr", "sabnzbd", "nzbget", "qbittorrent", "torrents", "usenet", "tv", "series", "sites", "unknown"
        };

        private readonly ISearchForNewSeries _searchProxy;
        private readonly IAddSeriesService _addSeriesService;
        private readonly ISeriesService _seriesService;
        private readonly IRootFolderService _rootFolderService;
        private readonly IQualityProfileService _qualityProfileService;
        private readonly Logger _logger;

        private readonly object _lock = new object();
        private readonly Dictionary<string, (DateTime RetryAfter, WatchFolderSiteAddResult Problem)> _skipped = new Dictionary<string, (DateTime RetryAfter, WatchFolderSiteAddResult Problem)>();
        private int _addedThisScan;

        public WatchFolderSiteAdder(ISearchForNewSeries searchProxy,
                                    IAddSeriesService addSeriesService,
                                    ISeriesService seriesService,
                                    IRootFolderService rootFolderService,
                                    IQualityProfileService qualityProfileService,
                                    Logger logger)
        {
            _searchProxy = searchProxy;
            _addSeriesService = addSeriesService;
            _seriesService = seriesService;
            _rootFolderService = rootFolderService;
            _qualityProfileService = qualityProfileService;
            _logger = logger;
        }

        public void StartScan()
        {
            lock (_lock)
            {
                _addedThisScan = 0;
            }
        }

        public WatchFolderSiteAddResult TryAddSite(WatchFolder watchFolder, string filePath, IEnumerable<string> extraCandidates = null, bool dryRun = false)
        {
            lock (_lock)
            {
                if (_addedThisScan >= MaxSitesPerScan)
                {
                    return Problem("WatchFolderReasonSiteLimit", MaxSitesPerScan.ToString());
                }

                WatchFolderSiteAddResult problem = null;

                // Studios the video hash pointed at come first, they are the most reliable
                var candidates = (extraCandidates ?? Enumerable.Empty<string>())
                    .Where(c => c.IsNotNullOrWhiteSpace())
                    .Concat(GetCandidates(watchFolder.Path, filePath))
                    .Distinct(StringComparer.OrdinalIgnoreCase);

                foreach (var candidate in candidates)
                {
                    var result = FindAndAdd(watchFolder, candidate, dryRun);

                    if (result?.Series != null)
                    {
                        result.FoundBy = candidate;
                        return result;
                    }

                    problem ??= result;
                }

                return problem;
            }
        }

        public WatchFolderSiteAddResult TryAddScenes(WatchFolder watchFolder, Series studio, bool dryRun = false)
        {
            lock (_lock)
            {
                if (_addedThisScan >= MaxSitesPerScan)
                {
                    return Problem("WatchFolderReasonSiteLimit", MaxSitesPerScan.ToString());
                }

                if (dryRun)
                {
                    return new WatchFolderSiteAddResult { Series = studio, IsNew = true };
                }

                // By id, there can be more sites with the same name
                var candidate = $"tpdb:{studio.TvdbId}";

                if (_skipped.TryGetValue(candidate, out var skipped) && skipped.RetryAfter > DateTime.UtcNow)
                {
                    return skipped.Problem;
                }

                return Search(candidate, candidate, out var problem) is { Count: 1 } found
                    ? Add(watchFolder, found[0], candidate, candidate)
                    : problem ?? Skip(candidate, NotFoundRetry, null);
            }
        }

        public static List<string> GetCandidates(string watchFolderPath, string filePath)
        {
            var candidates = new List<string>();
            var fileName = Path.GetFileNameWithoutExtension(filePath);

            // "Site.22.03.14.Performer.Title" names the site up front
            var parsed = Parser.Parser.ParseTitle(fileName);

            if (parsed?.SeriesTitle.IsNotNullOrWhiteSpace() == true)
            {
                candidates.Add(parsed.SeriesTitle);
            }

            // "Site - Title" / "[Site] Title"
            var prefix = WatchFolderSeriesResolver.GetSitePrefix(fileName);

            if (prefix != null)
            {
                candidates.Add(prefix);
            }

            if (fileName.StartsWith("["))
            {
                var end = fileName.IndexOf(']');

                if (end > 1)
                {
                    candidates.Add(fileName.Substring(1, end - 1));
                }
            }

            // Folders, nearest first: "Brazzers Collection 2015/…", "SiteRips/Blacked/2019/…"
            candidates.AddRange(WatchFolderSeriesResolver.GetFolderNames(watchFolderPath, filePath)
                                                         .Select(WatchFolderSeriesResolver.CleanCollectionName));

            return candidates.Select(c => c.Trim())
                             .Where(c => c.CleanSeriesTitle().Length >= MinimumNameLength)
                             .Where(c => !GenericNames.Contains(c.CleanSeriesTitle()))
                             .Where(c => !c.All(ch => char.IsDigit(ch) || char.IsWhiteSpace(ch)))
                             .Distinct(StringComparer.OrdinalIgnoreCase)
                             .ToList();
        }

        private WatchFolderSiteAddResult FindAndAdd(WatchFolder watchFolder, string candidate, bool dryRun)
        {
            var cleanCandidate = candidate.CleanSeriesTitle();

            if (_skipped.TryGetValue(cleanCandidate, out var skipped) && skipped.RetryAfter > DateTime.UtcNow)
            {
                return skipped.Problem;
            }

            var results = Search(candidate, cleanCandidate, out var problem);

            if (problem != null)
            {
                return problem;
            }

            var site = results?.FirstOrDefault(s => IsSameName(s, cleanCandidate));

            if (site == null)
            {
                return Skip(cleanCandidate, NotFoundRetry, null);
            }

            // Known under another name (alternate title, renamed site): use what is there
            var existing = _seriesService.FindByTvdbId(site.TvdbId);

            if (existing is { MoviesOnly: false })
            {
                return new WatchFolderSiteAddResult { Series = existing, IsNew = false };
            }

            if (dryRun)
            {
                return new WatchFolderSiteAddResult { Series = site, IsNew = true };
            }

            return Add(watchFolder, site, candidate, cleanCandidate);
        }

        private List<Series> Search(string candidate, string cleanCandidate, out WatchFolderSiteAddResult problem)
        {
            problem = null;

            try
            {
                return _searchProxy.SearchForNewSeries(candidate);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Auto import: looking up site '{0}' failed", candidate);
                problem = Skip(cleanCandidate, ErrorRetry, Problem("WatchFolderReasonSiteLookupFailed", $"{candidate}: {ex.Message}"));

                return null;
            }
        }

        private WatchFolderSiteAddResult Add(WatchFolder watchFolder, Series site, string candidate, string cleanCandidate)
        {
            var rootFolderPath = GetRootFolderPath(watchFolder);
            var qualityProfileId = GetQualityProfileId(watchFolder);

            if (rootFolderPath == null || qualityProfileId == 0)
            {
                _logger.Warn("Auto import: found site '{0}' for '{1}', but there is no root folder or quality profile to add it with", site.Title, candidate);
                return Problem("WatchFolderReasonSiteNoRootFolder", site.Title);
            }

            var monitor = watchFolder.AutoAddMonitor == MonitorTypes.Unknown ? MonitorTypes.Existing : watchFolder.AutoAddMonitor;

            site.RootFolderPath = rootFolderPath;
            site.QualityProfileId = qualityProfileId;
            site.Monitored = monitor != MonitorTypes.None;
            site.MonitorNewItems = monitor == MonitorTypes.All || monitor == MonitorTypes.Future ? NewItemMonitorTypes.All : NewItemMonitorTypes.None;
            site.Tags = new HashSet<int>();
            site.AddOptions = new AddSeriesOptions
            {
                Monitor = monitor,
                SearchForMissingEpisodes = false
            };

            try
            {
                var added = _addSeriesService.AddSeries(site);
                _addedThisScan++;
                _logger.Info("Auto import: added site '{0}' to {1} (found by '{2}')", added.Title, rootFolderPath, candidate);

                return new WatchFolderSiteAddResult { Series = added, IsNew = true };
            }
            catch (ValidationException ex)
            {
                // Usually: the site folder already exists for a site with another name
                _logger.Warn("Auto import: could not add site '{0}': {1}", site.Title, ex.Message);
                return Skip(cleanCandidate, NotFoundRetry, Problem("WatchFolderReasonSiteAddFailed", $"{site.Title}: {ex.Message}"));
            }
        }

        // Remembers the outcome, so the other files of the same site do not ask the metadata source again
        private WatchFolderSiteAddResult Skip(string cleanCandidate, TimeSpan retry, WatchFolderSiteAddResult problem)
        {
            _skipped[cleanCandidate] = (DateTime.UtcNow + retry, problem);

            return problem;
        }

        private static WatchFolderSiteAddResult Problem(string reason, string detail)
        {
            return new WatchFolderSiteAddResult { Problem = reason, ProblemDetail = detail };
        }

        private static bool IsSameName(Series site, string cleanCandidate)
        {
            if (site?.Title == null)
            {
                return false;
            }

            if (site.Title.CleanSeriesTitle() == cleanCandidate)
            {
                return true;
            }

            // "Brazzers Exxtra (2010)" style titles
            var withoutYear = Regex.Replace(site.Title, @"\s*\(\d{4}\)\s*$", string.Empty);

            return withoutYear.CleanSeriesTitle() == cleanCandidate;
        }

        public AddMovieOptions GetMovieOptions(WatchFolder watchFolder)
        {
            return new AddMovieOptions
            {
                RootFolderPath = GetRootFolderPath(watchFolder),
                QualityProfileId = GetQualityProfileId(watchFolder)
            };
        }

        private string GetRootFolderPath(WatchFolder watchFolder)
        {
            var rootFolders = _rootFolderService.All();

            if (watchFolder.AutoAddRootFolderPath.IsNotNullOrWhiteSpace() &&
                rootFolders.Any(r => r.Path.PathEquals(watchFolder.AutoAddRootFolderPath)))
            {
                return watchFolder.AutoAddRootFolderPath;
            }

            return rootFolders.OrderBy(r => r.Id).FirstOrDefault()?.Path;
        }

        private int GetQualityProfileId(WatchFolder watchFolder)
        {
            var profiles = _qualityProfileService.All();

            if (profiles.Any(p => p.Id == watchFolder.AutoAddQualityProfileId))
            {
                return watchFolder.AutoAddQualityProfileId;
            }

            return profiles.OrderBy(p => p.Id).FirstOrDefault()?.Id ?? 0;
        }
    }
}

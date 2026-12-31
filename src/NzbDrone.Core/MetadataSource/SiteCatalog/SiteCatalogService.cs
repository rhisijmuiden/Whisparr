using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MetadataSource.SiteCatalog
{
    public interface ISiteCatalogService
    {
        SiteBrowsePage Browse(SiteBrowseFilter filter);
        Dictionary<int, SiteCatalogEntry> GetEntries(IEnumerable<int> tpdbIds);

        /// <summary>The languages of these sites, without the ones that are unknown. Doesn't read the rest of the catalog.</summary>
        Dictionary<int, string> GetLanguages(IEnumerable<int> tpdbIds);
    }

    public class SiteCatalogService : ISiteCatalogService, IExecute<RefreshSiteCatalogCommand>
    {
        private const int ListPageSize = 100;
        private const int DetailsBatchSize = 300;
        private const int PriorityBatchSize = 100;
        private const int Parallelism = 4;
        private static readonly TimeSpan ListMaxAge = TimeSpan.FromDays(7);
        private static readonly TimeSpan DetailsMaxAge = TimeSpan.FromDays(7);
        private static readonly TimeSpan FailedRetryAfter = TimeSpan.FromDays(1);
        private static readonly TimeSpan SnapshotLifetime = TimeSpan.FromSeconds(30);

        // Sites shown in Browse Sites that have not been checked yet, handled before the rest
        private static readonly ConcurrentDictionary<int, byte> PrioritySites = new();

        private readonly ISiteCatalogRepository _repository;
        private readonly IBrowseSites _siteBrowser;
        private readonly IProvideSiteSummary _siteSummary;
        private readonly ISeriesService _seriesService;
        private readonly IManageCommandQueue _commandQueue;
        private readonly Logger _logger;

        private readonly object _snapshotLock = new();
        private List<SiteCatalogEntry> _snapshot;
        private DateTime _snapshotTime;

        public SiteCatalogService(ISiteCatalogRepository repository,
                                  IBrowseSites siteBrowser,
                                  IProvideSiteSummary siteSummary,
                                  ISeriesService seriesService,
                                  IManageCommandQueue commandQueue,
                                  Logger logger)
        {
            _repository = repository;
            _siteBrowser = siteBrowser;
            _siteSummary = siteSummary;
            _seriesService = seriesService;
            _commandQueue = commandQueue;
            _logger = logger;
        }

        public SiteBrowsePage Browse(SiteBrowseFilter filter)
        {
            filter ??= new SiteBrowseFilter();
            filter.Page = Math.Max(1, filter.Page);
            filter.PageSize = Math.Clamp(filter.PageSize, 1, 100);

            var entries = GetSnapshot();
            var libraryIds = _seriesService.AllSeriesTvdbIds().ToHashSet();

            if (entries.Count == 0)
            {
                // First use: page ThePornDB directly while the catalog is being built in the background
                var live = _siteBrowser.Browse(filter.Term, filter.Page, filter.PageSize);
                live.Source = "live";
                live.Catalog = new SiteCatalogStatus { HasApiKey = _siteBrowser.HasApiKey };
                _commandQueue.Push(new RefreshSiteCatalogCommand());

                return live;
            }

            var result = Filter(entries, filter, libraryIds, DateTime.UtcNow);

            result.Catalog = new SiteCatalogStatus
            {
                TotalSites = entries.Count,
                CheckedSites = entries.Count(e => e.DetailsUpdatedAt.HasValue),
                LastListRefresh = entries.Max(e => (DateTime?)e.ListedAt),
                LastDetailsRefresh = entries.Max(e => e.DetailsUpdatedAt),
                HasApiKey = _siteBrowser.HasApiKey
            };

            var notChecked = result.Records.Where(r => !r.DetailsChecked).Select(r => r.TpdbId).ToList();

            if (notChecked.Any())
            {
                foreach (var id in notChecked)
                {
                    PrioritySites.TryAdd(id, 0);
                }

                _commandQueue.Push(new RefreshSiteCatalogCommand { PriorityOnly = true });
            }

            return result;
        }

        public static SiteBrowsePage Filter(List<SiteCatalogEntry> entries, SiteBrowseFilter filter, HashSet<int> libraryIds, DateTime now)
        {
            var months = filter.EndedAfterMonths > 0 ? filter.EndedAfterMonths : SiteActivity.DefaultEndedAfterMonths;
            var compactTerm = SiteSearchNormalizer.Compact(SiteSearchNormalizer.Clean(filter.Term ?? string.Empty));

            var matches = entries.Select(e => new { Entry = e, Status = SiteActivity.GetStatus(e, months, now) });

            if (compactTerm.IsNotNullOrWhiteSpace())
            {
                matches = matches.Where(m => SiteSearchNormalizer.Compact(m.Entry.Title).Contains(compactTerm) ||
                                             SiteSearchNormalizer.Compact(m.Entry.ShortName).Contains(compactTerm) ||
                                             SiteSearchNormalizer.Compact(m.Entry.Network).Contains(compactTerm));
            }

            if (filter.HideInLibrary)
            {
                matches = matches.Where(m => !libraryIds.Contains(m.Entry.TpdbId));
            }

            // Facets are counted after search and "hide in library", but before the dropdown filters,
            // so every dropdown keeps showing all of its choices.
            var baseSet = matches.ToList();

            var facets = new SiteBrowseFacets
            {
                Networks = Count(baseSet.Select(m => m.Entry.Network).Where(n => n.IsNotNullOrWhiteSpace())),
                Countries = Count(baseSet.Select(m => m.Entry.Country ?? string.Empty)),
                Categories = Count(baseSet.SelectMany(m => m.Entry.Categories ?? new List<string>())),
                Languages = Count(baseSet.Select(m => NormalizeLanguage(m.Entry.Language))),
                Statuses = Count(baseSet.Select(m => m.Status.ToString().ToLowerInvariant()))
            };

            var selection = baseSet.AsEnumerable();

            if (filter.Status.IsNotNullOrWhiteSpace() && !filter.Status.Equals("all", StringComparison.OrdinalIgnoreCase) &&
                Enum.TryParse<SiteActivityStatus>(filter.Status, true, out var status))
            {
                selection = selection.Where(m => m.Status == status);
            }

            if (filter.Network.IsNotNullOrWhiteSpace())
            {
                selection = selection.Where(m => string.Equals(m.Entry.Network, filter.Network, StringComparison.OrdinalIgnoreCase));
            }

            if (filter.Country.IsNotNullOrWhiteSpace())
            {
                selection = filter.Country == "none"
                    ? selection.Where(m => m.Entry.Country.IsNullOrWhiteSpace())
                    : selection.Where(m => string.Equals(m.Entry.Country, filter.Country, StringComparison.OrdinalIgnoreCase));
            }

            if (filter.Category.IsNotNullOrWhiteSpace())
            {
                selection = selection.Where(m => m.Entry.Categories != null &&
                                                 m.Entry.Categories.Any(c => string.Equals(c, filter.Category, StringComparison.OrdinalIgnoreCase)));
            }

            if (filter.Language.IsNotNullOrWhiteSpace())
            {
                selection = filter.Language == "none"
                    ? selection.Where(m => NormalizeLanguage(m.Entry.Language).IsNullOrWhiteSpace())
                    : selection.Where(m => string.Equals(NormalizeLanguage(m.Entry.Language), filter.Language, StringComparison.OrdinalIgnoreCase));
            }

            var sort = (filter.Sort ?? "title").ToLowerInvariant();

            var ordered = sort switch
            {
                "latest" => selection.OrderByDescending(m => m.Entry.LastRelease ?? DateTime.MinValue).ThenBy(m => m.Entry.Title, StringComparer.OrdinalIgnoreCase),
                "scenes" => selection.OrderByDescending(m => m.Entry.SceneCount ?? -1).ThenBy(m => m.Entry.Title, StringComparer.OrdinalIgnoreCase),
                "network" => selection.OrderBy(m => m.Entry.Network ?? "￿", StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Entry.Title, StringComparer.OrdinalIgnoreCase),
                _ => selection.OrderBy(m => m.Entry.Title, StringComparer.OrdinalIgnoreCase)
            };

            var all = ordered.ToList();
            var totalPages = Math.Max(1, (int)Math.Ceiling(all.Count / (double)filter.PageSize));

            return new SiteBrowsePage
            {
                Page = filter.Page,
                PageSize = filter.PageSize,
                TotalRecords = all.Count,
                TotalPages = totalPages,
                Source = "catalog",
                Facets = facets,
                Records = all.Skip((filter.Page - 1) * filter.PageSize)
                             .Take(filter.PageSize)
                             .Select(m => ToItem(m.Entry, m.Status, libraryIds))
                             .ToList()
            };
        }

        private static SiteBrowseItem ToItem(SiteCatalogEntry entry, SiteActivityStatus status, HashSet<int> libraryIds)
        {
            return new SiteBrowseItem
            {
                TpdbId = entry.TpdbId,
                Title = entry.Title,
                ShortName = entry.ShortName,
                Network = entry.Network,
                Url = entry.Url,
                Logo = entry.Logo,
                Poster = entry.Poster,
                Favicon = entry.Favicon,
                InLibrary = libraryIds.Contains(entry.TpdbId),
                Country = entry.Country,
                Language = NormalizeLanguage(entry.Language),
                Categories = entry.Categories ?? new List<string>(),
                Status = status.ToString().ToLowerInvariant(),
                StatusReason = status == SiteActivityStatus.Ended ? (entry.MetadataEnded ? "metadata" : "noNewScenes") : null,
                SceneCount = entry.SceneCount,
                FirstRelease = entry.FirstRelease,
                LastRelease = entry.LastRelease,
                DetailsChecked = entry.DetailsUpdatedAt.HasValue
            };
        }

        public Dictionary<int, SiteCatalogEntry> GetEntries(IEnumerable<int> tpdbIds)
        {
            var ids = tpdbIds.ToHashSet();

            return GetSnapshot().Where(e => ids.Contains(e.TpdbId))
                                .GroupBy(e => e.TpdbId)
                                .ToDictionary(g => g.Key, g => g.First());
        }

        public Dictionary<int, string> GetLanguages(IEnumerable<int> tpdbIds)
        {
            return _repository.FindByTpdbIds(tpdbIds)
                              .Select(e => new { e.TpdbId, Language = NormalizeLanguage(e.Language) })
                              .Where(e => IsKnownLanguage(e.Language))
                              .ToDictionary(e => e.TpdbId, e => e.Language);
        }

        /// <summary>Normalized, without doubles and without the ones that are unknown.</summary>
        public static List<string> NormalizeLanguages(IEnumerable<string> languages)
        {
            return (languages ?? Enumerable.Empty<string>())
                .Select(NormalizeLanguage)
                .Where(IsKnownLanguage)
                .Distinct()
                .ToList();
        }

        private static bool IsKnownLanguage(string normalized)
        {
            // Media files use "und" for undetermined
            return normalized.IsNotNullOrWhiteSpace() && normalized != "und";
        }

        // The metadata server sends ISO codes in different cases and lengths, keep one spelling per language
        public static string NormalizeLanguage(string language)
        {
            if (language.IsNullOrWhiteSpace())
            {
                return string.Empty;
            }

            var value = language.Trim().ToLowerInvariant();
            var iso = IsoLanguages.Find(value);

            return iso?.TwoLetterCode ?? value;
        }

        private static List<SiteFacet> Count(IEnumerable<string> values)
        {
            return values.GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
                         .Select(g => new SiteFacet { Value = g.First(), Count = g.Count() })
                         .OrderByDescending(f => f.Count)
                         .ThenBy(f => f.Value, StringComparer.OrdinalIgnoreCase)
                         .ToList();
        }

        public void Execute(RefreshSiteCatalogCommand message)
        {
            if (!message.PriorityOnly)
            {
                var entries = _repository.All().ToList();
                var lastList = entries.Count > 0 ? entries.Max(e => e.ListedAt) : DateTime.MinValue;

                if (message.RefreshList || entries.Count == 0 || lastList < DateTime.UtcNow - ListMaxAge)
                {
                    if (_siteBrowser.HasApiKey)
                    {
                        RefreshList();
                    }
                    else
                    {
                        _logger.Debug("Site catalog list not refreshed: no ThePornDB API key");
                    }
                }
            }

            RefreshPriority();

            if (!message.PriorityOnly)
            {
                var now = DateTime.UtcNow;
                var stale = _repository.All()
                                       .Where(e => !e.DetailsUpdatedAt.HasValue ||
                                                   e.DetailsUpdatedAt < now - (e.DetailsError.IsNullOrWhiteSpace() ? DetailsMaxAge : FailedRetryAfter))
                                       .OrderBy(e => e.DetailsUpdatedAt.HasValue)
                                       .ThenBy(e => e.DetailsUpdatedAt)
                                       .Take(DetailsBatchSize)
                                       .ToList();

                if (stale.Any())
                {
                    _logger.ProgressInfo("Checking {0} sites for country, categories and newest scene", stale.Count);
                    RefreshDetails(stale);
                }
            }

            // Pick up sites that were opened in Browse Sites while this run was busy
            RefreshPriority();
            InvalidateSnapshot();
        }

        private void RefreshPriority()
        {
            while (!PrioritySites.IsEmpty)
            {
                var ids = PrioritySites.Keys.Take(PriorityBatchSize).ToList();

                foreach (var id in ids)
                {
                    PrioritySites.TryRemove(id, out _);
                }

                var lookup = ids.ToHashSet();
                var entries = _repository.All().Where(e => lookup.Contains(e.TpdbId) && !e.DetailsUpdatedAt.HasValue).ToList();

                if (entries.Any())
                {
                    RefreshDetails(entries);
                    InvalidateSnapshot();
                }
            }
        }

        private void RefreshList()
        {
            var started = DateTime.UtcNow;
            var existing = _repository.All().ToDictionary(e => e.TpdbId);
            var seen = new HashSet<int>();
            var toInsert = new List<SiteCatalogEntry>();
            var toUpdate = new List<SiteCatalogEntry>();
            var page = 1;
            var totalPages = 1;

            _logger.ProgressInfo("Downloading the ThePornDB site list");

            do
            {
                var result = _siteBrowser.FetchListPage(page, ListPageSize);
                totalPages = Math.Max(1, result.TotalPages);

                foreach (var site in result.Records.Where(s => seen.Add(s.TpdbId)))
                {
                    if (existing.TryGetValue(site.TpdbId, out var entry))
                    {
                        Apply(entry, site, started);
                        toUpdate.Add(entry);
                    }
                    else
                    {
                        entry = new SiteCatalogEntry();
                        Apply(entry, site, started);
                        entry.Country = SiteCountryResolver.FromUrl(site.Url);
                        toInsert.Add(entry);
                    }
                }

                if (page % 10 == 0)
                {
                    _logger.ProgressInfo("Downloading the ThePornDB site list ({0}/{1})", page, totalPages);
                }

                page++;

                if (page <= totalPages)
                {
                    Thread.Sleep(250);
                }
            }
            while (page <= totalPages);

            _repository.InsertMany(toInsert);
            _repository.UpdateMany(toUpdate);

            // Only clean up when the whole list came through, so a failed refresh never empties the catalog
            var removed = existing.Values.Where(e => !seen.Contains(e.TpdbId)).ToList();

            if (seen.Count > 0 && removed.Count < existing.Count / 2)
            {
                _repository.DeleteMany(removed);
            }

            InvalidateSnapshot();
            _logger.ProgressInfo("Site catalog updated: {0} sites ({1} new)", seen.Count, toInsert.Count);
        }

        private static void Apply(SiteCatalogEntry entry, SiteBrowseItem site, DateTime listedAt)
        {
            entry.TpdbId = site.TpdbId;
            entry.Title = site.Title;
            entry.ShortName = site.ShortName;
            entry.Network = site.Network;
            entry.Url = site.Url;
            entry.Logo = site.Logo;
            entry.Poster = site.Poster;
            entry.Favicon = site.Favicon;
            entry.ListedAt = listedAt;
        }

        private void RefreshDetails(List<SiteCatalogEntry> entries)
        {
            Parallel.ForEach(entries, new ParallelOptions { MaxDegreeOfParallelism = Parallelism }, entry =>
            {
                try
                {
                    var summary = _siteSummary.GetSiteSummary(entry.TpdbId);
                    ApplySummary(entry, summary);
                }
                catch (SeriesNotFoundException)
                {
                    entry.DetailsError = "Not found at the metadata source";
                    entry.Country ??= SiteCountryResolver.FromUrl(entry.Url);
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Could not check site {0} ({1})", entry.Title, entry.TpdbId);
                    entry.DetailsError = ex.Message;
                }

                entry.DetailsUpdatedAt = DateTime.UtcNow;
            });

            _repository.UpdateMany(entries);
        }

        public static void ApplySummary(SiteCatalogEntry entry, SiteSummary summary)
        {
            // ThePornDB has no language, country, categories or status, keep what the Whisparr server gave earlier
            entry.Language = summary.OriginalLanguage ?? entry.Language;
            entry.Country = SiteCountryResolver.Resolve(summary.Country, entry.Url, entry.Language) ?? entry.Country;

            var categories = (summary.Genres ?? new List<string>())
                .Concat(summary.Types ?? new List<string>())
                .Where(c => c.IsNotNullOrWhiteSpace())
                .Select(c => c.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (categories.Any() || entry.Categories == null)
            {
                entry.Categories = categories;
            }

            if (summary.Status.IsNotNullOrWhiteSpace())
            {
                entry.MetadataEnded = summary.Status.Equals("ended", StringComparison.OrdinalIgnoreCase);
            }

            entry.SceneCount = summary.SceneCount;
            entry.FirstRelease = summary.FirstRelease;
            entry.LastRelease = summary.LastRelease;
            entry.DetailsError = null;

            if (entry.Network.IsNullOrWhiteSpace() && summary.Network.IsNotNullOrWhiteSpace())
            {
                entry.Network = summary.Network;
            }
        }

        private List<SiteCatalogEntry> GetSnapshot()
        {
            lock (_snapshotLock)
            {
                if (_snapshot == null || DateTime.UtcNow - _snapshotTime > SnapshotLifetime)
                {
                    _snapshot = _repository.All().ToList();
                    _snapshotTime = DateTime.UtcNow;
                }

                return _snapshot;
            }
        }

        private void InvalidateSnapshot()
        {
            lock (_snapshotLock)
            {
                _snapshot = null;
            }
        }
    }
}

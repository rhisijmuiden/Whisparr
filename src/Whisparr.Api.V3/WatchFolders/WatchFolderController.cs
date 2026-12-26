using System;
using System.Collections.Generic;
using System.Linq;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Localization;
using NzbDrone.Core.MediaFiles.WatchFolders;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Validation.Paths;
using Whisparr.Http;
using Whisparr.Http.REST;
using Whisparr.Http.REST.Attributes;

namespace Whisparr.Api.V3.WatchFolders
{
    [V3ApiController]
    public class WatchFolderController : RestController<WatchFolderResource>
    {
        private readonly IWatchFolderService _watchFolderService;
        private readonly IWatchFolderItemRepository _itemRepository;
        private readonly ISeriesService _seriesService;
        private readonly IWatchFolderReviewService _reviewService;

        public WatchFolderController(IWatchFolderService watchFolderService,
                                     IWatchFolderItemRepository itemRepository,
                                     ISeriesService seriesService,
                                     IWatchFolderReviewService reviewService,
                                     ILocalizationService localizationService,
                                     PathExistsValidator pathExistsValidator,
                                     MappedNetworkDriveValidator mappedNetworkDriveValidator)
        {
            _watchFolderService = watchFolderService;
            _itemRepository = itemRepository;
            _seriesService = seriesService;
            _reviewService = reviewService;

            SharedValidator.RuleFor(c => c.Path)
                .Cascade(CascadeMode.Stop)
                .IsValidPath()
                .SetValidator(mappedNetworkDriveValidator)
                .SetValidator(pathExistsValidator)
                .SetValidator(new SystemFolderValidator())
                .Must((resource, path) => _watchFolderService.GetPathConflict(path, resource.Id) == null)
                .WithMessage((resource, path) => DescribeConflict(localizationService, _watchFolderService.FindPathConflict(path, resource.Id)));

            SharedValidator.RuleFor(c => c.ImportMode).IsInEnum();
            SharedValidator.RuleFor(c => c.AutoAddMonitor).IsInEnum();
            SharedValidator.RuleFor(c => c.MinimumConfidence).InclusiveBetween(0, 100);
        }

        private static string DescribeConflict(ILocalizationService localizationService, WatchFolderPathConflict conflict)
        {
            if (conflict == null)
            {
                return localizationService.GetLocalizedString("WatchFolderInvalidPath");
            }

            if (conflict.SiteTitle.IsNotNullOrWhiteSpace())
            {
                return localizationService.GetLocalizedString("WatchFolderOverlapsSiteFolderDetail", new Dictionary<string, object>
                {
                    { "site", conflict.SiteTitle },
                    { "path", conflict.ConflictPath }
                });
            }

            if (conflict.ConflictPath.IsNotNullOrWhiteSpace() &&
                (conflict.Reason == "WatchFolderOverlapsRootFolder" || conflict.Reason == "WatchFolderOverlapsWatchFolder"))
            {
                return localizationService.GetLocalizedString(conflict.Reason + "Detail", new Dictionary<string, object>
                {
                    { "path", conflict.ConflictPath }
                });
            }

            return localizationService.GetLocalizedString(conflict.Reason);
        }

        protected override WatchFolderResource GetResourceById(int id)
        {
            return ToResource(_watchFolderService.Get(id), CountItems());
        }

        [HttpGet]
        [Produces("application/json")]
        public List<WatchFolderResource> GetAll()
        {
            var counts = CountItems();

            return _watchFolderService.All().OrderBy(w => w.Path).Select(w => ToResource(w, counts)).ToList();
        }

        [RestPostById]
        [Consumes("application/json")]
        public ActionResult<WatchFolderResource> Create([FromBody] WatchFolderResource resource)
        {
            var model = _watchFolderService.Add(new WatchFolder
            {
                Path = resource.Path,
                Enabled = resource.Enabled,
                ImportMode = resource.ImportMode,
                CleanUpFolders = resource.CleanUpFolders,
                AutoAddSites = resource.AutoAddSites,
                ImportMovies = resource.ImportMovies,
                AutoAddRootFolderPath = resource.AutoAddRootFolderPath,
                AutoAddQualityProfileId = resource.AutoAddQualityProfileId,
                AutoAddMonitor = resource.AutoAddMonitor,
                DryRun = resource.DryRun,
                MinimumConfidence = resource.MinimumConfidence
            });

            return Created(model.Id);
        }

        [RestPutById]
        [Consumes("application/json")]
        public ActionResult<WatchFolderResource> Update([FromBody] WatchFolderResource resource)
        {
            var model = _watchFolderService.Get(resource.Id);
            model.Path = resource.Path;
            model.Enabled = resource.Enabled;
            model.ImportMode = resource.ImportMode;
            model.CleanUpFolders = resource.CleanUpFolders;
            model.AutoAddSites = resource.AutoAddSites;
            model.ImportMovies = resource.ImportMovies;
            model.AutoAddRootFolderPath = resource.AutoAddRootFolderPath;
            model.AutoAddQualityProfileId = resource.AutoAddQualityProfileId;
            model.AutoAddMonitor = resource.AutoAddMonitor;
            model.DryRun = resource.DryRun;
            model.MinimumConfidence = resource.MinimumConfidence;
            _watchFolderService.Update(model);

            return Accepted(model.Id);
        }

        [RestDeleteById]
        public void Delete(int id)
        {
            _watchFolderService.Delete(id);
        }

        [HttpGet("items")]
        [Produces("application/json")]
        public List<WatchFolderItemResource> GetItems(int? watchFolderId = null, WatchFolderItemStatus? status = null)
        {
            var folders = _watchFolderService.All().ToDictionary(w => w.Id, w => w.Path);
            var items = _itemRepository.All()
                                       .Where(i => !watchFolderId.HasValue || i.WatchFolderId == watchFolderId.Value)
                                       .Where(i => !status.HasValue || i.Status == status.Value)
                                       .OrderByDescending(i => i.LastAttempt)
                                       .Take(1000)
                                       .ToList();

            var seriesIds = items.Where(i => i.SeriesId.HasValue).Select(i => i.SeriesId.Value).Distinct().ToList();
            var series = seriesIds.Any()
                ? _seriesService.GetSeries(seriesIds).ToDictionary(s => s.Id)
                : new Dictionary<int, NzbDrone.Core.Tv.Series>();

            return items.Select(i => new WatchFolderItemResource
                                  {
                                      Id = i.Id,
                                      WatchFolderId = i.WatchFolderId,
                                      WatchFolderPath = folders.GetValueOrDefault(i.WatchFolderId),
                                      Path = i.Path,
                                      RelativePath = RelativePath(folders.GetValueOrDefault(i.WatchFolderId), i.Path),
                                      Size = i.Size,
                                      Status = i.Status,
                                      Reason = i.Reason,
                                      Message = i.Message,
                                      MatchedBy = i.MatchedBy,
                                      SeriesId = i.SeriesId,
                                      SeriesTitle = i.SeriesId.HasValue ? series.GetValueOrDefault(i.SeriesId.Value)?.Title : null,
                                      SeriesTitleSlug = i.SeriesId.HasValue ? series.GetValueOrDefault(i.SeriesId.Value)?.TitleSlug : null,
                                      Attempts = i.Attempts,
                                      FirstSeen = i.FirstSeen,
                                      LastAttempt = i.LastAttempt,
                                      Confidence = i.Confidence,
                                      EpisodeId = i.EpisodeId,
                                      CandidateCount = WatchFolderReviewService.ParseIds(i.CandidateEpisodeIds).Count
                                  })
                                  .ToList();
        }

        // Forget the outcome so the next scan tries the file again right away
        [HttpDelete("items/{id:int}")]
        public void ForgetItem(int id)
        {
            _itemRepository.Delete(id);
        }

        [HttpGet("items/{id:int}/candidates")]
        [Produces("application/json")]
        public List<WatchFolderCandidateResource> GetCandidates(int id)
        {
            return ToCandidates(_reviewService.GetCandidates(id));
        }

        // Look up a scene by hand, for files whose scene was not recognised
        [HttpGet("items/{id:int}/scenes")]
        [Produces("application/json")]
        public List<WatchFolderCandidateResource> SearchScenes(int id, string term)
        {
            return ToCandidates(_reviewService.SearchScenes(id, term));
        }

        // Delete a file the library already has (goes to the recycle bin when there is one)
        [HttpDelete("items/{id:int}/file")]
        public void RemoveDuplicate(int id)
        {
            _reviewService.RemoveDuplicate(id);
        }

        private List<WatchFolderCandidateResource> ToCandidates(List<Episode> episodes)
        {
            var series = episodes.Any()
                ? _seriesService.GetSeries(episodes.Select(e => e.SeriesId).Distinct()).ToDictionary(s => s.Id)
                : new Dictionary<int, NzbDrone.Core.Tv.Series>();

            return episodes.Select(e => new WatchFolderCandidateResource
                           {
                               EpisodeId = e.Id,
                               SeriesId = e.SeriesId,
                               SeriesTitle = series.GetValueOrDefault(e.SeriesId)?.Title,
                               Title = e.Title,
                               ItemType = e.ItemType,
                               AirDate = e.AirDate,
                               Runtime = e.Runtime,
                               Performers = e.Actors?.Select(a => a.Name).Where(n => n.IsNotNullOrWhiteSpace()).ToList() ?? new List<string>(),
                               HasFile = e.EpisodeFileId > 0
                           })
                           .ToList();
        }

        // Import a file from the review queue as the chosen scene
        [HttpPost("items/{id:int}/approve")]
        [Consumes("application/json")]
        public ActionResult ApproveItem(int id, [FromBody] WatchFolderApproveResource resource)
        {
            var item = _reviewService.Approve(id, resource?.EpisodeId, resource?.Remember ?? true);

            return Ok(new { item.Id, item.Status, item.Reason, item.Message });
        }

        [HttpGet("rules")]
        [Produces("application/json")]
        public List<WatchFolderRuleResource> GetRules()
        {
            var rules = _reviewService.GetRules();
            var series = rules.Any()
                ? _seriesService.GetSeries(rules.Select(r => r.SeriesId).Distinct()).ToDictionary(s => s.Id)
                : new Dictionary<int, NzbDrone.Core.Tv.Series>();

            return rules.Select(r => new WatchFolderRuleResource
                        {
                            Id = r.Id,
                            WatchFolderId = r.WatchFolderId,
                            FolderPath = r.FolderPath,
                            SeriesId = r.SeriesId,
                            SeriesTitle = series.GetValueOrDefault(r.SeriesId)?.Title,
                            SeriesTitleSlug = series.GetValueOrDefault(r.SeriesId)?.TitleSlug,
                            Created = r.Created
                        })
                        .OrderBy(r => r.FolderPath)
                        .ToList();
        }

        [HttpDelete("rules/{id:int}")]
        public void DeleteRule(int id)
        {
            _reviewService.DeleteRule(id);
        }

        private Dictionary<int, Dictionary<WatchFolderItemStatus, int>> CountItems()
        {
            return _itemRepository.All()
                                  .GroupBy(i => i.WatchFolderId)
                                  .ToDictionary(g => g.Key, g => g.GroupBy(i => i.Status).ToDictionary(s => s.Key, s => s.Count()));
        }

        private WatchFolderResource ToResource(WatchFolder model, Dictionary<int, Dictionary<WatchFolderItemStatus, int>> counts)
        {
            var access = _watchFolderService.CheckAccess(model);
            var folderCounts = counts.GetValueOrDefault(model.Id) ?? new Dictionary<WatchFolderItemStatus, int>();

            return new WatchFolderResource
            {
                Id = model.Id,
                Path = model.Path,
                Enabled = model.Enabled,
                ImportMode = model.ImportMode,
                CleanUpFolders = model.CleanUpFolders,
                AutoAddSites = model.AutoAddSites,
                ImportMovies = model.ImportMovies,
                AutoAddRootFolderPath = model.AutoAddRootFolderPath,
                AutoAddQualityProfileId = model.AutoAddQualityProfileId,
                AutoAddMonitor = model.AutoAddMonitor,
                DryRun = model.DryRun,
                MinimumConfidence = model.MinimumConfidence,
                LastScan = model.LastScan,
                LastScanError = model.LastScanError,
                LastScanDetail = model.LastScanDetail,
                Exists = access.Exists,
                Readable = access.Readable,
                Writable = access.Writable,
                Problem = access.Problem,
                Imported = folderCounts.GetValueOrDefault(WatchFolderItemStatus.Imported),
                Waiting = folderCounts.GetValueOrDefault(WatchFolderItemStatus.Waiting),
                NoMatch = folderCounts.GetValueOrDefault(WatchFolderItemStatus.NoMatch),
                Rejected = folderCounts.GetValueOrDefault(WatchFolderItemStatus.Rejected),
                Failed = folderCounts.GetValueOrDefault(WatchFolderItemStatus.Failed),
                NeedsReview = folderCounts.GetValueOrDefault(WatchFolderItemStatus.NeedsReview),
                Preview = folderCounts.GetValueOrDefault(WatchFolderItemStatus.Preview),
                InLibrary = folderCounts.GetValueOrDefault(WatchFolderItemStatus.InLibrary)
            };
        }

        private static string RelativePath(string root, string path)
        {
            if (root == null || path == null || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            return path.Substring(root.Length).TrimStart('/', '\\');
        }
    }

    public class WatchFolderResource : RestResource
    {
        public string Path { get; set; }
        public bool Enabled { get; set; } = true;
        public WatchFolderImportMode ImportMode { get; set; } = WatchFolderImportMode.Move;
        public bool CleanUpFolders { get; set; } = true;
        public bool AutoAddSites { get; set; } = true;
        public bool ImportMovies { get; set; }
        public string AutoAddRootFolderPath { get; set; }
        public int AutoAddQualityProfileId { get; set; }
        public MonitorTypes AutoAddMonitor { get; set; } = MonitorTypes.Existing;
        public bool DryRun { get; set; }
        public int MinimumConfidence { get; set; } = 80;
        public DateTime? LastScan { get; set; }
        public string LastScanError { get; set; }
        public string LastScanDetail { get; set; }
        public bool Exists { get; set; }
        public bool Readable { get; set; }
        public bool Writable { get; set; }
        public string Problem { get; set; }
        public int Imported { get; set; }
        public int Waiting { get; set; }
        public int NoMatch { get; set; }
        public int Rejected { get; set; }
        public int Failed { get; set; }
        public int NeedsReview { get; set; }
        public int Preview { get; set; }
        public int InLibrary { get; set; }
    }

    public class WatchFolderItemResource : RestResource
    {
        public int WatchFolderId { get; set; }
        public string WatchFolderPath { get; set; }
        public string Path { get; set; }
        public string RelativePath { get; set; }
        public long Size { get; set; }
        public WatchFolderItemStatus Status { get; set; }
        public string Reason { get; set; }
        public string Message { get; set; }
        public string MatchedBy { get; set; }
        public int? SeriesId { get; set; }
        public string SeriesTitle { get; set; }
        public string SeriesTitleSlug { get; set; }
        public int Attempts { get; set; }
        public DateTime FirstSeen { get; set; }
        public DateTime LastAttempt { get; set; }
        public int? Confidence { get; set; }
        public int? EpisodeId { get; set; }
        public int CandidateCount { get; set; }
    }

    public class WatchFolderCandidateResource
    {
        public int EpisodeId { get; set; }
        public int SeriesId { get; set; }
        public string SeriesTitle { get; set; }
        public EpisodeItemType ItemType { get; set; }
        public string Title { get; set; }
        public string AirDate { get; set; }
        public int Runtime { get; set; }
        public List<string> Performers { get; set; }
        public bool HasFile { get; set; }
    }

    public class WatchFolderApproveResource
    {
        public int? EpisodeId { get; set; }
        public bool Remember { get; set; } = true;
    }

    public class WatchFolderRuleResource
    {
        public int Id { get; set; }
        public int WatchFolderId { get; set; }
        public string FolderPath { get; set; }
        public int SeriesId { get; set; }
        public string SeriesTitle { get; set; }
        public string SeriesTitleSlug { get; set; }
        public DateTime Created { get; set; }
    }
}

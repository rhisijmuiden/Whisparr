using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaFiles.EpisodeImport;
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

        List<WatchFolderRule> GetRules();
        void DeleteRule(int id);
    }

    public class WatchFolderReviewService : IWatchFolderReviewService
    {
        private readonly IWatchFolderService _watchFolderService;
        private readonly IWatchFolderItemRepository _itemRepository;
        private readonly IWatchFolderRuleRepository _ruleRepository;
        private readonly IEpisodeService _episodeService;
        private readonly ISeriesService _seriesService;
        private readonly IMakeImportDecision _importDecisionMaker;
        private readonly IImportApprovedEpisodes _importApprovedEpisodes;
        private readonly Logger _logger;

        public WatchFolderReviewService(IWatchFolderService watchFolderService,
                                        IWatchFolderItemRepository itemRepository,
                                        IWatchFolderRuleRepository ruleRepository,
                                        IEpisodeService episodeService,
                                        ISeriesService seriesService,
                                        IMakeImportDecision importDecisionMaker,
                                        IImportApprovedEpisodes importApprovedEpisodes,
                                        Logger logger)
        {
            _watchFolderService = watchFolderService;
            _itemRepository = itemRepository;
            _ruleRepository = ruleRepository;
            _episodeService = episodeService;
            _seriesService = seriesService;
            _importDecisionMaker = importDecisionMaker;
            _importApprovedEpisodes = importApprovedEpisodes;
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

            return ids.Any() ? _episodeService.GetEpisodes(ids) : new List<Episode>();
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
                item.Status = WatchFolderItemStatus.Rejected;
                item.Reason = "WatchFolderReasonRejected";
                item.Message = string.Join("; ", results.SelectMany(r => r.Errors).Distinct());
            }

            _itemRepository.Update(item);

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

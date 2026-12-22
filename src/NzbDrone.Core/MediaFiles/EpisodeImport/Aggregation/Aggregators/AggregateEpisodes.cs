using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.StashDb;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MediaFiles.EpisodeImport.Aggregation.Aggregators
{
    public class AggregateEpisodes : IAggregateLocalEpisode
    {
        private readonly IParsingService _parsingService;
        private readonly IEpisodeService _episodeService;
        private readonly ITrackedDownloadService _trackedDownloadService;
        private readonly IStashDbProxy _stashDbProxy;
        private readonly IVideoHashService _videoHashService;
        private readonly Logger _logger;

        public AggregateEpisodes(IParsingService parsingService,
                                 IEpisodeService episodeService,
                                 ITrackedDownloadService trackedDownloadService,
                                 IStashDbProxy stashDbProxy,
                                 IVideoHashService videoHashService,
                                 Logger logger)
        {
            _parsingService = parsingService;
            _episodeService = episodeService;
            _trackedDownloadService = trackedDownloadService;
            _stashDbProxy = stashDbProxy;
            _videoHashService = videoHashService;
            _logger = logger;
        }

        public LocalEpisode Aggregate(LocalEpisode localEpisode, DownloadClientItem downloadClientItem)
        {
            localEpisode.Episodes = GetEpisodes(localEpisode);

            return localEpisode;
        }

        private ParsedEpisodeInfo GetBestEpisodeInfo(LocalEpisode localEpisode)
        {
            var parsedEpisodeInfo = localEpisode.FileEpisodeInfo;
            var downloadClientEpisodeInfo = localEpisode.DownloadClientEpisodeInfo;
            var folderEpisodeInfo = localEpisode.FolderEpisodeInfo;

            if (!localEpisode.OtherVideoFiles && !SceneChecker.IsSceneTitle(Path.GetFileNameWithoutExtension(localEpisode.Path)))
            {
                if (downloadClientEpisodeInfo != null &&
                    PreferOtherEpisodeInfo(parsedEpisodeInfo, downloadClientEpisodeInfo))
                {
                    parsedEpisodeInfo = localEpisode.DownloadClientEpisodeInfo;
                }
                else if (folderEpisodeInfo != null &&
                         PreferOtherEpisodeInfo(parsedEpisodeInfo, folderEpisodeInfo))
                {
                    parsedEpisodeInfo = localEpisode.FolderEpisodeInfo;
                }
            }

            if (parsedEpisodeInfo == null)
            {
                parsedEpisodeInfo = GetSpecialEpisodeInfo(localEpisode, parsedEpisodeInfo);
            }

            return parsedEpisodeInfo;
        }

        private ParsedEpisodeInfo GetSpecialEpisodeInfo(LocalEpisode localEpisode, ParsedEpisodeInfo parsedEpisodeInfo)
        {
            var title = Path.GetFileNameWithoutExtension(localEpisode.Path);
            var specialEpisodeInfo = _parsingService.ParseSpecialEpisodeTitle(parsedEpisodeInfo, title, localEpisode.Series);

            return specialEpisodeInfo;
        }

        private List<Episode> GetEpisodes(LocalEpisode localEpisode)
        {
            // Check if this is a force download that should bypass normal episode parsing
            if (IsForceDownload(localEpisode))
            {
                var trackedDownload = _trackedDownloadService.Find(localEpisode.DownloadItem.DownloadId);

                // For force downloads, ensure we have proper FileEpisodeInfo to prevent other aggregators from failing
                if (localEpisode.FileEpisodeInfo == null)
                {
                    localEpisode.FileEpisodeInfo = trackedDownload.RemoteEpisode.ParsedEpisodeInfo ?? new ParsedEpisodeInfo
                    {
                        Quality = trackedDownload.RemoteEpisode.ParsedEpisodeInfo?.Quality ?? new QualityModel(),
                        Languages = trackedDownload.RemoteEpisode.Languages
                    };
                }

                // Return the explicitly specified episodes, bypassing all parsing logic
                return trackedDownload.RemoteEpisode.Episodes;
            }

            var bestEpisodeInfoForEpisodes = GetBestEpisodeInfo(localEpisode);
            var isMediaFile = MediaFileExtensions.Extensions.Contains(Path.GetExtension(localEpisode.Path));

            // If normal parsing fails, try to match by external ID from the filename
            if (bestEpisodeInfoForEpisodes == null)
            {
                var episodes = TryMatchByExternalId(localEpisode);
                if (episodes != null && episodes.Any())
                {
                    localEpisode.EpisodeMatchedBy = "ExternalId";
                    return episodes;
                }

                return TryMatchByTitle(localEpisode);
            }

            var parsedEpisodes = _parsingService.GetEpisodes(bestEpisodeInfoForEpisodes, localEpisode.Series, localEpisode.SceneSource);

            if (parsedEpisodes.Empty())
            {
                return TryMatchByTitle(localEpisode, bestEpisodeInfoForEpisodes.AirDate);
            }

            localEpisode.EpisodeMatchedBy = "Parsed";

            return parsedEpisodes;
        }

        private List<Episode> TryMatchByTitle(LocalEpisode localEpisode, string airDate = null)
        {
            localEpisode.CandidateEpisodes = new List<Episode>();

            if (localEpisode.Series == null || localEpisode.Path.IsNullOrWhiteSpace())
            {
                return new List<Episode>();
            }

            var names = new[]
            {
                Path.GetFileNameWithoutExtension(localEpisode.Path),
                Path.GetFileName(Path.GetDirectoryName(localEpisode.Path)),
                localEpisode.DownloadItem?.Title
            };

            // Look through every year of the site instead of only the parsed one, file name first, then folder and download name.
            var episodes = _episodeService.GetEpisodeBySeries(localEpisode.Series.Id);
            var sameDay = airDate.IsNotNullOrWhiteSpace() ? episodes.Where(e => e.AirDate == airDate).ToList() : new List<Episode>();

            // Several scenes on the date in the file name ("site.24.04.22.maria.kazi"): the performers named pick one.
            var episode = sameDay.Count > 1 ? SceneTitleMatcher.FindByPerformers(sameDay, names) : null;

            if (episode != null)
            {
                _logger.Debug("Matched '{0}' to scene '{1}' ({2}) by date and performers", localEpisode.Path, episode.Title, episode.AirDate);
                localEpisode.EpisodeMatchedBy = "DatePerformers";
            }
            else
            {
                var titleMatch = SceneTitleMatcher.Match(episodes, false, names);
                episode = titleMatch.Episode;

                if (episode != null)
                {
                    _logger.Debug("Matched '{0}' to scene '{1}' ({2}) by title", localEpisode.Path, episode.Title, episode.AirDate);
                    localEpisode.EpisodeMatchedBy = "Title";
                }
                else
                {
                    episode = TryMatchByStashDb(localEpisode, episodes);

                    // The site name itself can hold a performer's name, that says nothing about the scene
                    var namesWithoutSite = names.Select(n => SceneSuggester.RemoveSiteName(n, localEpisode.Series.Title)).ToArray();

                    if (episode == null && !titleMatch.Candidates.Any())
                    {
                        episode = SceneSuggester.FindByTitleWords(episodes, localEpisode.Series.Title, names);

                        if (episode != null)
                        {
                            _logger.Debug("Matched '{0}' to scene '{1}' ({2}) by the words of its title", localEpisode.Path, episode.Title, episode.AirDate);
                            localEpisode.EpisodeMatchedBy = "TitleWords";
                        }
                    }

                    if (episode == null)
                    {
                        // Title unknown, but the performers in the name point at one scene of this site
                        episode = SceneTitleMatcher.FindByPerformersOnly(episodes, airDate, 1, namesWithoutSite);

                        if (episode != null)
                        {
                            _logger.Debug("Matched '{0}' to scene '{1}' ({2}) by performers", localEpisode.Path, episode.Title, episode.AirDate);
                            localEpisode.EpisodeMatchedBy = SceneSuggester.NamesOtherPerformer(episode, namesWithoutSite[0]) ? "PerformersPartial" : "Performers";
                        }
                    }

                    if (episode == null)
                    {
                        localEpisode.CandidateEpisodes = titleMatch.Candidates.Any() ? titleMatch.Candidates :
                                                         sameDay.Any() ? sameDay :
                                                         SceneTitleMatcher.FindTiedByPerformers(episodes, namesWithoutSite);
                    }
                }
            }

            if (episode == null)
            {
                return new List<Episode>();
            }

            if (localEpisode.FileEpisodeInfo == null)
            {
                var filename = Path.GetFileName(localEpisode.Path);

                localEpisode.FileEpisodeInfo = new ParsedEpisodeInfo
                {
                    ReleaseTitle = Path.GetFileNameWithoutExtension(localEpisode.Path),
                    SeriesTitle = localEpisode.Series.Title,
                    Quality = QualityParser.ParseQuality(filename),
                    Languages = LanguageParser.ParseLanguages(filename),
                    ReleaseGroup = Parser.Parser.ParseReleaseGroup(filename)
                };
            }

            return new List<Episode> { episode };
        }

        private Episode TryMatchByStashDb(LocalEpisode localEpisode, List<Episode> episodes)
        {
            if (!_stashDbProxy.CanLookUpHashes || !MediaFileExtensions.Extensions.Contains(Path.GetExtension(localEpisode.Path)))
            {
                return null;
            }

            try
            {
                // The video fingerprint identifies the file whatever it is called, then StashDB's title and date pick the scene.
                var scenes = _stashDbProxy.FindByOsHashAnywhere(_videoHashService.GetHash(localEpisode));
                var byHash = scenes.Any();

                if (!scenes.Any())
                {
                    var name = Path.GetFileNameWithoutExtension(localEpisode.Path);
                    scenes = _stashDbProxy.SearchScenes($"{localEpisode.Series.Title} {SiteSearchNormalizer.Clean(name)}", 5);
                }

                foreach (var scene in scenes)
                {
                    var episode = StashDbSceneMatcher.FindMatch(episodes, scene);

                    if (episode != null)
                    {
                        _logger.Debug("Matched '{0}' to scene '{1}' ({2}) through StashDB scene {3}", localEpisode.Path, episode.Title, episode.AirDate, scene.Id);
                        localEpisode.EpisodeMatchedBy = byHash ? "Hash" : "StashDbSearch";
                        return episode;
                    }
                }
            }
            catch (StashDbException ex)
            {
                _logger.Warn("StashDB lookup for '{0}' failed: {1}", localEpisode.Path, ex.Message);
            }

            return null;
        }

        private List<Episode> TryMatchByExternalId(LocalEpisode localEpisode)
        {
            // Try to extract external ID from the filename
            var filename = Path.GetFileName(localEpisode.Path);
            var filenameExternalId = Parser.Parser.ParseExternalIdFromFilename(filename);

            if (filenameExternalId.IsNullOrWhiteSpace())
            {
                return null;
            }

            _logger.Debug("Attempting to match file by external ID: {0}", filenameExternalId);

            // First, check if we have a tracked download with matching episode info
            if (localEpisode.DownloadItem != null)
            {
                var trackedDownload = _trackedDownloadService.Find(localEpisode.DownloadItem.DownloadId);

                if (trackedDownload?.RemoteEpisode?.Episodes != null && trackedDownload.RemoteEpisode.Episodes.Any())
                {
                    // Check if the tracked download's episode has a matching external ID
                    var trackedEpisode = trackedDownload.RemoteEpisode.Episodes.FirstOrDefault();
                    if (trackedEpisode != null &&
                        !trackedEpisode.ExternalId.IsNullOrWhiteSpace() &&
                        string.Equals(trackedEpisode.ExternalId, filenameExternalId, System.StringComparison.OrdinalIgnoreCase))
                    {
                        _logger.Debug("Matched file to episode via external ID from tracked download: {0}", filenameExternalId);

                        // Update FileEpisodeInfo from the tracked download to help other aggregators
                        if (localEpisode.FileEpisodeInfo == null)
                        {
                            localEpisode.FileEpisodeInfo = trackedDownload.RemoteEpisode.ParsedEpisodeInfo ?? new ParsedEpisodeInfo
                            {
                                Quality = trackedDownload.RemoteEpisode.ParsedEpisodeInfo?.Quality ?? new QualityModel(),
                                Languages = trackedDownload.RemoteEpisode.Languages,
                                ExternalId = filenameExternalId
                            };
                        }

                        return trackedDownload.RemoteEpisode.Episodes;
                    }
                }
            }

            // Fallback: Query database for episode with matching external ID
            // This handles cases like manual imports or files from another instance
            var episode = _episodeService.FindByExternalId(filenameExternalId);

            if (episode != null)
            {
                // Verify the episode belongs to the series we're importing to
                if (localEpisode.Series != null && episode.SeriesId != localEpisode.Series.Id)
                {
                    _logger.Debug(
                        "External ID {0} matched episode in different series (expected: {1}, found: {2}). Skipping.",
                        filenameExternalId,
                        localEpisode.Series.Id,
                        episode.SeriesId);
                    return null;
                }

                _logger.Debug("Matched file to episode via external ID from database: {0}", filenameExternalId);

                // Update FileEpisodeInfo for other aggregators
                if (localEpisode.FileEpisodeInfo == null)
                {
                    localEpisode.FileEpisodeInfo = new ParsedEpisodeInfo
                    {
                        Quality = QualityParser.ParseQuality(filename),
                        Languages = LanguageParser.ParseLanguages(filename),
                        ExternalId = filenameExternalId
                    };
                }

                return new List<Episode> { episode };
            }

            return null;
        }

        private bool PreferOtherEpisodeInfo(ParsedEpisodeInfo fileEpisodeInfo, ParsedEpisodeInfo otherEpisodeInfo)
        {
            if (fileEpisodeInfo == null)
            {
                return true;
            }

            return true;
        }

        private bool IsForceDownload(LocalEpisode localEpisode)
        {
            if (localEpisode.DownloadItem != null)
            {
                var trackedDownload = _trackedDownloadService.Find(localEpisode.DownloadItem.DownloadId);
                return trackedDownload?.RemoteEpisode?.ShouldOverride == true;
            }

            return false;
        }
    }
}

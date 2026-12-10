using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.MediaFiles.EpisodeImport.Specifications
{
    /// <summary>
    /// Rejects a file when the exact same video (same OpenSubtitles hash and size) is already in the library,
    /// whatever it is called. Renamed re-releases and site rips of a scene you already have are caught this way.
    /// </summary>
    public class DuplicateVideoSpecification : IImportDecisionEngineSpecification
    {
        private readonly IVideoHashService _videoHashService;
        private readonly IConfigService _configService;
        private readonly Logger _logger;

        public DuplicateVideoSpecification(IVideoHashService videoHashService, IConfigService configService, Logger logger)
        {
            _videoHashService = videoHashService;
            _configService = configService;
            _logger = logger;
        }

        public SpecificationPriority Priority => SpecificationPriority.Disk;

        public ImportSpecDecision IsSatisfiedBy(LocalEpisode localEpisode, DownloadClientItem downloadClientItem)
        {
            if (!_configService.RejectDuplicateVideos)
            {
                return ImportSpecDecision.Accept();
            }

            if (localEpisode.ExistingFile)
            {
                // Files already inside the site folder are being rescanned, not imported.
                return ImportSpecDecision.Accept();
            }

            var hash = _videoHashService.GetHash(localEpisode);

            if (hash.IsNullOrWhiteSpace())
            {
                return ImportSpecDecision.Accept();
            }

            var duplicate = _videoHashService.FindDuplicates(hash, localEpisode.Path)
                                             .FirstOrDefault(f => localEpisode.Size <= 0 || f.Size == localEpisode.Size);

            if (duplicate == null)
            {
                return ImportSpecDecision.Accept();
            }

            _logger.Debug("'{0}' has the same video hash {1} as '{2}'", localEpisode.Path, hash, duplicate.RelativePath);

            return ImportSpecDecision.Reject(ImportRejectionReason.DuplicateVideo, "Same video is already in the library: {0}", duplicate.RelativePath);
        }
    }
}

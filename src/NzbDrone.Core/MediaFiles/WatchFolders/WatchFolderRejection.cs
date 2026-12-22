using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    public class WatchFolderExplanation
    {
        public WatchFolderItemStatus Status { get; set; }
        public string Reason { get; set; }
        public string Detail { get; set; }
    }

    /// <summary>
    /// Turns the reasons an import was refused into one reason the user understands, with the facts behind it.
    /// </summary>
    public static class WatchFolderRejection
    {
        // In order of importance: with several rejections the first one listed here explains it
        private static readonly (ImportRejectionReason Rejection, WatchFolderItemStatus Status, string Reason)[] Known =
        {
            (ImportRejectionReason.DuplicateVideo, WatchFolderItemStatus.InLibrary, "WatchFolderReasonSameVideo"),
            (ImportRejectionReason.Sample, WatchFolderItemStatus.Rejected, "WatchFolderReasonSample"),
            (ImportRejectionReason.SampleIndeterminate, WatchFolderItemStatus.Failed, "WatchFolderReasonUnreadableVideo"),
            (ImportRejectionReason.NoAudio, WatchFolderItemStatus.Rejected, "WatchFolderReasonNoAudio"),
            (ImportRejectionReason.MinimumFreeSpace, WatchFolderItemStatus.Failed, "WatchFolderReasonNoSpace"),
            (ImportRejectionReason.FileLocked, WatchFolderItemStatus.Failed, "WatchFolderReasonFileLocked"),
            (ImportRejectionReason.Unpacking, WatchFolderItemStatus.Failed, "WatchFolderReasonUnpacking"),
            (ImportRejectionReason.Error, WatchFolderItemStatus.Failed, "WatchFolderReasonImportFailed"),
            (ImportRejectionReason.DecisionError, WatchFolderItemStatus.Failed, "WatchFolderReasonImportFailed"),
            (ImportRejectionReason.UnableToParse, WatchFolderItemStatus.Rejected, "WatchFolderReasonUnclearName"),
            (ImportRejectionReason.NotQualityUpgrade, WatchFolderItemStatus.InLibrary, "WatchFolderReasonBetterFile"),
            (ImportRejectionReason.NotRevisionUpgrade, WatchFolderItemStatus.InLibrary, "WatchFolderReasonBetterFile"),
            (ImportRejectionReason.NotCustomFormatUpgrade, WatchFolderItemStatus.InLibrary, "WatchFolderReasonBetterFile")
        };

        public static WatchFolderExplanation Explain(ImportDecision decision)
        {
            var rejections = decision.Rejections.ToList();
            var messages = rejections.Select(r => r.Message).Where(m => m.IsNotNullOrWhiteSpace()).Distinct().ToList();

            foreach (var (rejection, status, reason) in Known)
            {
                if (rejections.Any(r => r.Reason == rejection))
                {
                    return new WatchFolderExplanation
                    {
                        Status = status,
                        Reason = reason,
                        Detail = Describe(reason, decision.LocalEpisode) ?? Join(messages)
                    };
                }
            }

            return new WatchFolderExplanation { Status = WatchFolderItemStatus.Rejected, Reason = "WatchFolderReasonRejected", Detail = Join(messages) };
        }

        private static string Describe(string reason, LocalEpisode localEpisode)
        {
            if (reason == "WatchFolderReasonSample" && localEpisode.MediaInfo != null)
            {
                var expected = localEpisode.Episodes.Sum(e => e.Runtime);

                return expected > 0 ? $"{localEpisode.MediaInfo.RunTime:h\\:mm\\:ss} / {expected} min" : $"{localEpisode.MediaInfo.RunTime:h\\:mm\\:ss}";
            }

            if (reason == "WatchFolderReasonBetterFile")
            {
                var existing = localEpisode.Episodes.Where(e => e.EpisodeFileId > 0).Select(e => e.EpisodeFile?.Value).FirstOrDefault(f => f != null);

                if (existing != null)
                {
                    return $"{existing.RelativePath} ({existing.Quality?.Quality?.Name}, {existing.Size.SizeSuffix()}) > {localEpisode.Quality?.Quality?.Name}, {localEpisode.Size.SizeSuffix()}";
                }
            }

            return null;
        }

        private static string Join(List<string> messages)
        {
            return messages.Any() ? string.Join("; ", messages) : null;
        }
    }
}

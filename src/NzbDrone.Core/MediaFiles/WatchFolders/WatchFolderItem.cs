using System;
using NzbDrone.Core.Datastore;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    public enum WatchFolderItemStatus
    {
        // File is still being written or is locked, tried again next scan
        Waiting = 0,
        Imported = 1,

        // No site or scene in the library fits the file
        NoMatch = 2,

        // Site found but the import itself was refused (quality, not an upgrade, scene unknown, ...)
        Rejected = 3,

        // Disk errors: no permission, file vanished, disk full
        Failed = 4
    }

    /// <summary>
    /// What happened to one file of a watch folder, so the UI can explain why a file was not imported.
    /// </summary>
    public class WatchFolderItem : ModelBase
    {
        public int WatchFolderId { get; set; }
        public string Path { get; set; }
        public long Size { get; set; }
        public DateTime LastWriteTime { get; set; }
        public WatchFolderItemStatus Status { get; set; }
        public string Reason { get; set; }
        public string Message { get; set; }
        public string MatchedBy { get; set; }
        public int? SeriesId { get; set; }
        public int Attempts { get; set; }
        public DateTime FirstSeen { get; set; }
        public DateTime LastAttempt { get; set; }
    }
}

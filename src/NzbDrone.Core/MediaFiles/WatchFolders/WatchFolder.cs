using System;
using NzbDrone.Core.Datastore;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    public enum WatchFolderImportMode
    {
        Move = 1,
        Copy = 2
    }

    /// <summary>
    /// A folder outside the download clients (collections, abandoned server dumps) that is watched
    /// and imported automatically whenever its files can be matched to a scene in the library.
    /// </summary>
    public class WatchFolder : ModelBase
    {
        public string Path { get; set; }
        public bool Enabled { get; set; }
        public WatchFolderImportMode ImportMode { get; set; }
        public bool CleanUpFolders { get; set; }
        public DateTime? LastScan { get; set; }
        public string LastScanError { get; set; }
        public string LastScanDetail { get; set; }
    }
}

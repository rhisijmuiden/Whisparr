using System;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Tv;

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

        // Add a site that is not in the library yet when a file can be traced to it
        public bool AutoAddSites { get; set; }

        // Empty: first root folder / quality profile
        public string AutoAddRootFolderPath { get; set; }
        public int AutoAddQualityProfileId { get; set; }
        public MonitorTypes AutoAddMonitor { get; set; } = MonitorTypes.Existing;

        // Try files that match no scene as a complete movie, and add that movie
        public bool ImportMovies { get; set; }

        // Only show what would happen: nothing is moved, copied or added
        public bool DryRun { get; set; }

        // Matches below this score (0-100) wait in the review queue instead of being imported
        public int MinimumConfidence { get; set; } = 80;
        public DateTime? LastScan { get; set; }
        public string LastScanError { get; set; }
        public string LastScanDetail { get; set; }
    }
}

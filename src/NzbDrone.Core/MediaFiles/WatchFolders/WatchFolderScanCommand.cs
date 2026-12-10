using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    public class WatchFolderScanCommand : Command
    {
        // Also retry files that did not match or were refused before, instead of waiting for the retry interval
        public bool Force { get; set; }

        public override bool SendUpdatesToClient => true;
        public override bool UpdateScheduledTask => !Force;
    }
}

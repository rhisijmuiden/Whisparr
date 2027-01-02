using System.Collections.Generic;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Performers
{
    public class PerformerSiteCleanupCommand : Command
    {
        public List<int> SeriesIds { get; set; } = new List<int>();

        public override bool SendUpdatesToClient => true;

        public override bool IsLongRunning => true;

        public override bool RequiresDiskAccess => true;

        public override string CompletionMessage => "Completed";
    }
}

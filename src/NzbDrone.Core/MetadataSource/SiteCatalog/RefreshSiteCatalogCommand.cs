using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.MetadataSource.SiteCatalog
{
    public class RefreshSiteCatalogCommand : Command
    {
        // Download the full site list again, even when the last list refresh is recent
        public bool RefreshList { get; set; }

        // Only check the sites that someone is looking at in Browse Sites right now
        public bool PriorityOnly { get; set; }

        public override bool SendUpdatesToClient => true;
        public override bool UpdateScheduledTask => !RefreshList && !PriorityOnly;
    }
}

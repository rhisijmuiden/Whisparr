using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // 224 is reserved for the site catalog (Browse Sites filters)
    [Migration(225)]
    public class add_watch_folder_auto_add_sites : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("WatchFolders")
                 .AddColumn("AutoAddSites").AsBoolean().NotNullable().WithDefaultValue(true)
                 .AddColumn("AutoAddRootFolderPath").AsString().Nullable()
                 .AddColumn("AutoAddQualityProfileId").AsInt32().NotNullable().WithDefaultValue(0)
                 .AddColumn("AutoAddMonitor").AsInt32().NotNullable().WithDefaultValue(4);
        }
    }
}

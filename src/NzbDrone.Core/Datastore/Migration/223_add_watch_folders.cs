using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(223)]
    public class add_watch_folders : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("WatchFolders")
                  .WithColumn("Path").AsString().NotNullable().Unique()
                  .WithColumn("Enabled").AsBoolean().NotNullable().WithDefaultValue(true)
                  .WithColumn("ImportMode").AsInt32().NotNullable().WithDefaultValue(1)
                  .WithColumn("CleanUpFolders").AsBoolean().NotNullable().WithDefaultValue(true)
                  .WithColumn("LastScan").AsDateTimeOffset().Nullable()
                  .WithColumn("LastScanError").AsString().Nullable()
                  .WithColumn("LastScanDetail").AsString().Nullable();

            Create.TableForModel("WatchFolderItems")
                  .WithColumn("WatchFolderId").AsInt32().NotNullable().Indexed()
                  .WithColumn("Path").AsString().NotNullable()
                  .WithColumn("Size").AsInt64().NotNullable()
                  .WithColumn("LastWriteTime").AsDateTimeOffset().NotNullable()
                  .WithColumn("Status").AsInt32().NotNullable()
                  .WithColumn("Reason").AsString().Nullable()
                  .WithColumn("Message").AsString().Nullable()
                  .WithColumn("MatchedBy").AsString().Nullable()
                  .WithColumn("SeriesId").AsInt32().Nullable()
                  .WithColumn("Attempts").AsInt32().NotNullable().WithDefaultValue(0)
                  .WithColumn("FirstSeen").AsDateTimeOffset().NotNullable()
                  .WithColumn("LastAttempt").AsDateTimeOffset().NotNullable();
        }
    }
}

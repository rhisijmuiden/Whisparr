using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(226)]
    public class watch_folder_review_queue : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("WatchFolders")
                 .AddColumn("DryRun").AsBoolean().NotNullable().WithDefaultValue(false)
                 .AddColumn("MinimumConfidence").AsInt32().NotNullable().WithDefaultValue(80);

            Alter.Table("WatchFolderItems")
                 .AddColumn("Confidence").AsInt32().Nullable()
                 .AddColumn("EpisodeId").AsInt32().Nullable()
                 .AddColumn("CandidateEpisodeIds").AsString().Nullable();

            Create.TableForModel("WatchFolderRules")
                  .WithColumn("WatchFolderId").AsInt32().NotNullable().Indexed()
                  .WithColumn("FolderPath").AsString().NotNullable()
                  .WithColumn("SeriesId").AsInt32().NotNullable()
                  .WithColumn("Created").AsDateTimeOffset().NotNullable();
        }
    }
}

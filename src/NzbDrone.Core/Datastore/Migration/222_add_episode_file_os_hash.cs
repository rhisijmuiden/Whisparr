using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(222)]
    public class add_episode_file_os_hash : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // OpenSubtitles style video hash, used to spot the same video under another name and to match on StashDB.
            Alter.Table("EpisodeFiles").AddColumn("OsHash").AsString().Nullable();
            Create.Index("IX_EpisodeFiles_OsHash").OnTable("EpisodeFiles").OnColumn("OsHash").Ascending();
        }
    }
}

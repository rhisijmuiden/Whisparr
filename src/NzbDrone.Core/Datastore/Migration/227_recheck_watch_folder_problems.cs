using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(227)]
    public class recheck_watch_folder_problems : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // No match (2) and refused (3): forget the old, vague outcome so the next scans look at these files again.
            // Only the outcome is removed, never a file.
            Execute.Sql("DELETE FROM \"WatchFolderItems\" WHERE \"Status\" IN (2, 3)");
        }
    }
}

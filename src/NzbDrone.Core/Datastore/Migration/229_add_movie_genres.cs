using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(229)]
    public class add_movie_genres : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // Only filled for movies
            Alter.Table("Episodes")
                 .AddColumn("Genres").AsString().Nullable();

            // Movies that are already in the library get their genres from a refresh, don't wait a week for it
            Execute.Sql("UPDATE \"ScheduledTasks\" SET \"LastExecution\" = '2000-01-01 00:00:00Z' WHERE \"TypeName\" = 'NzbDrone.Core.Movies.RefreshMoviesCommand'");
        }
    }
}

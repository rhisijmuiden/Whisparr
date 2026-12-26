using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(228)]
    public class add_movies : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // 0 = scene, 1 = movie. Everything that exists today is a scene.
            Alter.Table("Episodes")
                 .AddColumn("ItemType").AsInt32().NotNullable().WithDefaultValue(0);

            Alter.Table("Series")
                 .AddColumn("MoviesOnly").AsBoolean().NotNullable().WithDefaultValue(false);

            Alter.Table("WatchFolders")
                 .AddColumn("ImportMovies").AsBoolean().NotNullable().WithDefaultValue(false);

            Alter.Table("NamingConfig")
                 .AddColumn("MovieFormat").AsString().NotNullable().WithDefaultValue("{Movie Title} ({Release Year}) [{Quality Full}]");

            Create.Index().OnTable("Episodes").OnColumn("ItemType");
        }
    }
}

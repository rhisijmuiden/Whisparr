using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(230)]
    public class add_performer_folders : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // Filled for the folder of a followed performer, empty for a site
            Alter.Table("Series")
                 .AddColumn("PerformerId").AsString().Nullable();

            // The site of a scene in the folder of a performer, 0 when the series itself is the site
            Alter.Table("Episodes")
                 .AddColumn("SiteId").AsInt32().NotNullable().WithDefaultValue(0)
                 .AddColumn("SiteTitle").AsString().Nullable();

            Create.Index("IX_Episodes_TvdbId_SiteId").OnTable("Episodes").OnColumn("TvdbId").Ascending().OnColumn("SiteId").Ascending();
            Create.Index("IX_Episodes_SiteId").OnTable("Episodes").OnColumn("SiteId").Ascending();
        }
    }
}

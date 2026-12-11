using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(224)]
    public class add_site_catalog : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("SiteCatalog")
                  .WithColumn("TpdbId").AsInt32().NotNullable().Unique()
                  .WithColumn("Title").AsString().NotNullable()
                  .WithColumn("ShortName").AsString().Nullable()
                  .WithColumn("Network").AsString().Nullable()
                  .WithColumn("Url").AsString().Nullable()
                  .WithColumn("Logo").AsString().Nullable()
                  .WithColumn("Poster").AsString().Nullable()
                  .WithColumn("Favicon").AsString().Nullable()
                  .WithColumn("Country").AsString().Nullable()
                  .WithColumn("Language").AsString().Nullable()
                  .WithColumn("Categories").AsString().NotNullable().WithDefaultValue("[]")
                  .WithColumn("MetadataEnded").AsBoolean().NotNullable().WithDefaultValue(false)
                  .WithColumn("SceneCount").AsInt32().Nullable()
                  .WithColumn("FirstRelease").AsDateTimeOffset().Nullable()
                  .WithColumn("LastRelease").AsDateTimeOffset().Nullable()
                  .WithColumn("ListedAt").AsDateTimeOffset().NotNullable()
                  .WithColumn("DetailsUpdatedAt").AsDateTimeOffset().Nullable()
                  .WithColumn("DetailsError").AsString().Nullable();
        }
    }
}

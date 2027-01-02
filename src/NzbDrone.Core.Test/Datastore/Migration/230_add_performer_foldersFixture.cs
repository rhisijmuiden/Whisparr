using System;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    public class add_performer_foldersFixture : MigrationTest<add_performer_folders>
    {
        [Test]
        public void should_keep_existing_scenes_as_scenes_of_their_site()
        {
            var db = WithMigrationTestDb(c =>
            {
                c.Insert.IntoTable("Episodes").Row(new
                {
                    SeriesId = 1,
                    TvdbId = 10,
                    SeasonNumber = 2024,
                    Title = "Scene",
                    EpisodeFileId = 0,
                    Monitored = true,
                    Runtime = 30,
                    AirDate = "2024-01-02"
                });
            });

            var episode = db.Query("SELECT \"SiteId\", \"SiteTitle\" FROM \"Episodes\"").Single();

            Convert.ToInt32(episode["SiteId"]).Should().Be(0);
            (episode["SiteTitle"] is null or DBNull).Should().BeTrue();
            db.Query("SELECT \"PerformerId\" FROM \"Series\"").Should().BeEmpty();
        }
    }
}

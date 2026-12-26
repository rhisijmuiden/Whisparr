using System;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common.Datastore;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    public class add_moviesFixture : MigrationTest<add_movies>
    {
        [Test]
        public void should_keep_existing_rows_as_scenes_of_a_normal_site()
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

                c.Insert.IntoTable("NamingConfig").Row(new
                {
                    MultiEpisodeStyle = 0,
                    RenameEpisodes = true,
                    ReplaceIllegalCharacters = true
                });
            });

            var episode = db.Query("SELECT \"ItemType\", \"Title\" FROM \"Episodes\"").Single();
            Convert.ToInt32(episode["ItemType"]).Should().Be(0);
            episode["Title"].Should().Be("Scene");

            db.Query("SELECT \"MovieFormat\" FROM \"NamingConfig\"").Single()["MovieFormat"].Should().Be(NamingConfig.Default.MovieFormat);
        }

        [Test]
        public void should_add_the_columns_and_index()
        {
            var db = WithMigrationTestDb();

            db.Query("SELECT \"MoviesOnly\" FROM \"Series\"").Should().BeEmpty();
            db.Query("SELECT \"ImportMovies\" FROM \"WatchFolders\"").Should().BeEmpty();

            var sql = PostgresDatabase.GetTestOptions().Host.IsNotNullOrWhiteSpace()
                ? "SELECT indexname FROM pg_indexes WHERE tablename = 'Episodes'"
                : "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'Episodes'";

            db.Query(sql).Select(row => row.Values.First().ToString()).Should().Contain("IX_Episodes_ItemType");
        }
    }
}

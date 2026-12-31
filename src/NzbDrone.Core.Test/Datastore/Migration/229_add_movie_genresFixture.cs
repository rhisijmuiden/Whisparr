using System;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Jobs;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    public class add_movie_genresFixture : MigrationTest<add_movie_genres>
    {
        [Test]
        public void should_add_an_empty_column()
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

            var episode = db.Query("SELECT \"Title\", \"Genres\" FROM \"Episodes\"").Single();
            episode["Title"].Should().Be("Scene");
            (episode["Genres"] is null or DBNull).Should().BeTrue();
        }

        [Test]
        public void should_make_only_the_refresh_of_movies_due()
        {
            var lastExecution = DateTime.UtcNow.AddMinutes(-1);

            var db = WithMigrationTestDb(c =>
            {
                foreach (var typeName in new[] { typeof(RefreshMoviesCommand).FullName, "Other" })
                {
                    c.Insert.IntoTable("ScheduledTasks").Row(new
                    {
                        TypeName = typeName,
                        Interval = 7 * 24 * 60,
                        LastExecution = lastExecution
                    });
                }
            });

            var tasks = db.Query<ScheduledTask>("SELECT \"TypeName\", \"Interval\", \"LastExecution\" FROM \"ScheduledTasks\"").ToDictionary(t => t.TypeName);

            tasks[typeof(RefreshMoviesCommand).FullName].LastExecution.Should().BeCloseTo(new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), TimeSpan.FromDays(1));
            tasks["Other"].LastExecution.Should().BeAfter(DateTime.UtcNow.AddDays(-2));
        }
    }
}

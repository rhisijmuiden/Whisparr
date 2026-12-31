using System;
using System.Collections.Generic;
using System.Linq;
using Dapper;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.TvTests.EpisodeRepositoryTests
{
    [TestFixture]
    public class MoviesFixture : DbTest<EpisodeRepository, Episode>
    {
        private Series _studio;
        private Episode _scene;
        private Episode _movie;

        [SetUp]
        public void Setup()
        {
            // Unmonitored, like a studio that is only there for its movies
            _studio = Db.Insert(Builder<Series>.CreateNew().With(s => s.Id = 0).With(s => s.Runtime = 30).With(s => s.Monitored = false).With(s => s.MoviesOnly = true).Build());

            _scene = Db.Insert(GivenRow(EpisodeItemType.Scene));
            _movie = Db.Insert(GivenRow(EpisodeItemType.Movie));
        }

        // Same id, date and year on purpose: only ItemType tells them apart
        private Episode GivenRow(EpisodeItemType itemType)
        {
            return Builder<Episode>.CreateNew()
                                   .With(e => e.Id = 0)
                                   .With(e => e.ItemType = itemType)
                                   .With(e => e.SeriesId = _studio.Id)
                                   .With(e => e.TvdbId = 77)
                                   .With(e => e.ExternalId = "abc")
                                   .With(e => e.AbsoluteEpisodeNumber = 3)
                                   .With(e => e.SeasonNumber = 2024)
                                   .With(e => e.AirDate = "2024-05-01")
                                   .With(e => e.AirDateUtc = new DateTime(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc))
                                   .With(e => e.EpisodeFileId = 0)
                                   .With(e => e.Monitored = true)
                                   .Build();
        }

        private static PagingSpec<Episode> GivenPaging()
        {
            return new PagingSpec<Episode> { Page = 1, PageSize = 10, SortKey = "Id", SortDirection = SortDirection.Ascending };
        }

        [Test]
        public void should_not_mix_up_a_movie_and_a_scene_with_the_same_id()
        {
            Subject.FindMovie(77).Id.Should().Be(_movie.Id);
            Subject.FindByExternalId("abc").Id.Should().Be(_scene.Id);
            Subject.Find(_studio.Id, 3).Id.Should().Be(_scene.Id);
            Subject.Find(_studio.Id, "2024-05-01").Select(e => e.Id).Should().Equal(_scene.Id);
        }

        [Test]
        public void should_keep_the_genres_of_a_movie()
        {
            _movie.Genres = new List<string> { "Drama", "Comedy, dark" };
            Subject.Update(_movie);

            Subject.GetMovies().Single().Genres.Should().Equal("Drama", "Comedy, dark");
            Subject.Get(_scene.Id).Genres.Should().BeEmpty();
        }

        [Test]
        public void should_read_and_update_a_scene_from_before_genres_existed()
        {
            using (var conn = Mocker.Resolve<IMainDatabase>().OpenConnection())
            {
                conn.Execute("UPDATE \"Episodes\" SET \"Genres\" = NULL");
            }

            var scene = Subject.Get(_scene.Id);
            scene.Genres.Should().NotBeNull().And.BeEmpty();

            scene.Title = "New title";
            Subject.Update(scene);

            Subject.Get(_scene.Id).Title.Should().Be("New title");
            Subject.Get(_scene.Id).Genres.Should().BeEmpty();
            Subject.GetMovies().Single().Genres.Should().BeEmpty();
        }

        [Test]
        public void should_not_find_a_scene_as_movie()
        {
            Subject.Delete(_movie.Id);

            Subject.FindMovie(77).Should().BeNull();
        }

        [Test]
        public void should_only_return_movies()
        {
            Subject.GetMovies().Select(e => e.Id).Should().Equal(_movie.Id);
        }

        [Test]
        public void should_not_change_movies_when_a_year_is_unmonitored()
        {
            Subject.SetMonitoredBySeason(_studio.Id, 2024, false);

            Subject.Get(_scene.Id).Monitored.Should().BeFalse();
            Subject.Get(_movie.Id).Monitored.Should().BeTrue();
        }

        [Test]
        public void should_show_monitored_movies_of_an_unmonitored_studio_in_the_calendar()
        {
            var episodes = Subject.EpisodesBetweenDates(new DateTime(2024, 4, 1), new DateTime(2024, 6, 1), false);

            episodes.Select(e => e.Id).Should().Equal(_movie.Id);
        }

        [Test]
        public void should_list_monitored_movies_of_an_unmonitored_studio_as_missing()
        {
            var spec = GivenPaging();
            spec.FilterExpressions.Add(v => v.Monitored == true && (v.Series.Monitored == true || v.ItemType == EpisodeItemType.Movie));

            var result = Subject.EpisodesWithoutFiles(spec, false);

            result.Records.Select(e => e.Id).Should().Equal(_movie.Id);
            result.TotalRecords.Should().Be(1);
        }

        [Test]
        public void should_list_only_the_scene_as_unmonitored()
        {
            var spec = GivenPaging();
            spec.FilterExpressions.Add(v => v.Monitored == false || (v.Series.Monitored == false && v.ItemType == EpisodeItemType.Scene));

            Subject.EpisodesWithoutFiles(spec, false).Records.Select(e => e.Id).Should().Equal(_scene.Id);
        }

        [Test]
        public void should_list_movies_without_a_release_date_as_missing()
        {
            _movie.AirDateUtc = null;
            _movie.AirDate = null;
            _movie.SeasonNumber = 1;
            Subject.Update(_movie);

            Subject.EpisodesWithoutFiles(GivenPaging(), false).Records.Select(e => e.Id).Should().BeEquivalentTo(new List<int> { _scene.Id, _movie.Id });
        }
    }
}

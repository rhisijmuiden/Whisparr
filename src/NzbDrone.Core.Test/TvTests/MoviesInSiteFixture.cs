using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using FluentValidation.Results;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.TvTests
{
    [TestFixture]
    public class RefreshEpisodesWithMoviesFixture : CoreTest<RefreshEpisodeService>
    {
        private readonly List<Episode> _inserted = new List<Episode>();
        private readonly List<Episode> _updated = new List<Episode>();
        private readonly List<Episode> _deleted = new List<Episode>();
        private Series _series;
        private Episode _movie;

        [SetUp]
        public void Setup()
        {
            _inserted.Clear();
            _updated.Clear();
            _deleted.Clear();

            _series = new Series { Id = 5, Title = "Studio", Seasons = new List<Season>() };
            _movie = new Episode { Id = 1, SeriesId = 5, ItemType = EpisodeItemType.Movie, TvdbId = 77, Title = "Movie", SeasonNumber = 2024, AirDate = "2024-05-01", Monitored = true };

            var service = Mocker.GetMock<IEpisodeService>();
            service.Setup(s => s.InsertMany(It.IsAny<List<Episode>>())).Callback<List<Episode>>(_inserted.AddRange);
            service.Setup(s => s.UpdateMany(It.IsAny<List<Episode>>())).Callback<List<Episode>>(_updated.AddRange);
            service.Setup(s => s.DeleteMany(It.IsAny<List<Episode>>())).Callback<List<Episode>>(_deleted.AddRange);
        }

        private static Episode Remote(int tvdbId)
        {
            return new Episode
            {
                TvdbId = tvdbId,
                Title = "Scene",
                SeasonNumber = 2024,
                AirDate = "2024-05-01",
                AirDateUtc = new DateTime(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                Actors = new List<Actor>()
            };
        }

        private void GivenExisting(params Episode[] episodes)
        {
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(5)).Returns(episodes.ToList());
        }

        [Test]
        public void should_not_delete_a_movie_that_is_not_in_the_scene_list()
        {
            GivenExisting(_movie, new Episode { Id = 2, SeriesId = 5, TvdbId = 9, Title = "Gone", SeasonNumber = 2024 });

            Subject.RefreshEpisodeInfo(_series, new List<Episode> { Remote(10) });

            _deleted.Select(e => e.Id).Should().Equal(2);
            _updated.Should().NotContain(e => e.IsMovie);
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_not_delete_a_movie_when_the_site_has_no_scenes()
        {
            GivenExisting(_movie);

            Subject.RefreshEpisodeInfo(_series, new List<Episode>());

            _deleted.Should().BeEmpty();
            _updated.Should().BeEmpty();
        }

        [Test]
        public void should_add_a_scene_with_the_same_id_as_a_movie_instead_of_overwriting_the_movie()
        {
            GivenExisting(_movie);

            Subject.RefreshEpisodeInfo(_series, new List<Episode> { Remote(77) });

            _inserted.Should().ContainSingle();
            _inserted[0].ItemType.Should().Be(EpisodeItemType.Scene);
            _updated.Should().BeEmpty();
            _deleted.Should().BeEmpty();
            _movie.Title.Should().Be("Movie");
            ExceptionVerification.IgnoreWarns();
        }
    }

    [TestFixture]
    public class MonitorSiteWithMoviesFixture : CoreTest<EpisodeMonitoredService>
    {
        [TestCase(MonitorTypes.None)]
        [TestCase(MonitorTypes.All)]
        public void should_not_change_movies(MonitorTypes monitor)
        {
            var series = new Series { Id = 5, Title = "Studio", Seasons = new List<Season> { new Season { SeasonNumber = 2024 } } };
            var movie = new Episode { Id = 1, ItemType = EpisodeItemType.Movie, SeasonNumber = 2024, Monitored = monitor == MonitorTypes.None };
            var scene = new Episode { Id = 2, SeasonNumber = 2024, AirDateUtc = DateTime.UtcNow.AddDays(-5), Monitored = monitor == MonitorTypes.None };
            var before = movie.Monitored;

            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(5)).Returns(new List<Episode> { movie, scene });

            Subject.SetEpisodeMonitoredStatus(series, new MonitoringOptions { Monitor = monitor });

            movie.Monitored.Should().Be(before);
            scene.Monitored.Should().Be(monitor == MonitorTypes.All);
            Mocker.GetMock<IEpisodeService>().Verify(s => s.UpdateEpisodes(It.Is<List<Episode>>(l => l.Any(e => e.IsMovie))), Times.Never());
        }
    }

    [TestFixture]
    public class AddMoviesOnlySiteFixture : CoreTest<AddSeriesService>
    {
        private Series _existing;

        [SetUp]
        public void Setup()
        {
            _existing = new Series
            {
                Id = 5,
                TvdbId = 20,
                Title = "Studio",
                MoviesOnly = true,
                Path = "/movies/Studio",
                RootFolderPath = "/movies/",
                QualityProfileId = 1,
                Seasons = new List<Season>()
            };

            Mocker.GetMock<IBuildFileNames>().Setup(s => s.GetSeriesFolder(It.IsAny<Series>(), null)).Returns<Series, NamingConfig>((s, n) => s.Title);
            Mocker.GetMock<IAddSeriesValidator>().Setup(s => s.Validate(It.IsAny<Series>())).Returns(new ValidationResult());
            Mocker.GetMock<ISeriesService>().Setup(s => s.AllSeriesTvdbIds()).Returns(new List<int>());
            Mocker.GetMock<ISeriesService>().Setup(s => s.AddSeries(It.IsAny<Series>())).Returns<Series>(s => s);
            Mocker.GetMock<ISeriesService>().Setup(s => s.AddSeries(It.IsAny<List<Series>>())).Returns<List<Series>>(s => s);
            Mocker.GetMock<ISeriesService>().Setup(s => s.ConvertToFullSeries(It.IsAny<Series>())).Returns<Series>(s => s);
        }

        private void GivenSiteData()
        {
            var info = new Series { TvdbId = 20, Title = "Studio", Seasons = new List<Season> { new Season { SeasonNumber = 2024 } } };

            Mocker.GetMock<IProvideSeriesInfo>().Setup(s => s.GetSeriesInfo(20)).Returns(new Tuple<Series, List<Episode>>(info, new List<Episode>()));
        }

        private static Series NewSite()
        {
            return new Series { TvdbId = 20, Title = "Studio", RootFolderPath = "/scenes/", QualityProfileId = 4, Monitored = true, Seasons = new List<Season>() };
        }

        [Test]
        public void should_turn_a_movie_studio_into_a_site_instead_of_adding_it_twice()
        {
            GivenSiteData();
            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByTvdbId(20)).Returns(_existing);

            var result = Subject.AddSeries(NewSite());

            result.Id.Should().Be(5);
            result.MoviesOnly.Should().BeFalse();
            result.Monitored.Should().BeTrue();
            result.QualityProfileId.Should().Be(4);
            result.Path.Should().Be("/movies/Studio", "the movies are in that folder");
            Mocker.GetMock<ISeriesService>().Verify(s => s.AddSeries(It.IsAny<Series>()), Times.Never());
        }

        [Test]
        public void should_turn_a_movie_studio_into_a_site_when_adding_many()
        {
            GivenSiteData();
            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByTvdbId(20)).Returns(_existing);

            var result = Subject.AddSeries(new List<Series> { NewSite() }, true);

            result.Should().ContainSingle(s => s.Id == 5 && !s.MoviesOnly);
            result.Single().LastInfoSync.Should().BeNull("its scenes still have to come");
        }

        [Test]
        public void should_add_a_movie_studio_without_years()
        {
            var studio = NewSite();
            studio.MoviesOnly = true;
            studio.Seasons = new List<Season> { new Season { SeasonNumber = 2024 } };

            var result = Subject.AddSeries(studio);

            result.MoviesOnly.Should().BeTrue();
            result.Seasons.Should().BeEmpty();
            Mocker.GetMock<IProvideSeriesInfo>().Verify(s => s.GetSeriesInfo(It.IsAny<int>()), Times.Never(), "that loads all scenes");
        }
    }

    [TestFixture]
    public class RefreshMoviesOnlySiteFixture : CoreTest<RefreshSeriesService>
    {
        private Series _studio;

        [SetUp]
        public void Setup()
        {
            _studio = new Series { Id = 5, TvdbId = 20, Title = "Studio", MoviesOnly = true, Path = "/movies/Studio", Seasons = new List<Season>() };

            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(5)).Returns(_studio);
        }

        [Test]
        public void should_update_the_studio_but_not_add_scenes()
        {
            Mocker.GetMock<IProvideMovieInfo>().SetupGet(s => s.HasApiKey).Returns(true);
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetStudio(20)).Returns(new Series { TvdbId = 20, Title = "Studio", Overview = "About" });

            Subject.Execute(new Core.Tv.Commands.RefreshSeriesCommand(new List<int> { 5 }));

            Mocker.GetMock<ISeriesService>().Verify(s => s.UpdateSeries(It.Is<Series>(x => x.Overview == "About" && x.MoviesOnly && x.Seasons.Count == 0), It.IsAny<bool>(), It.IsAny<bool>()), Times.AtLeastOnce());
            Mocker.GetMock<IProvideSeriesInfo>().Verify(s => s.GetSeriesInfo(It.IsAny<int>()), Times.Never());
            Mocker.GetMock<IRefreshEpisodeService>().Verify(s => s.RefreshEpisodeInfo(It.IsAny<Series>(), It.IsAny<IEnumerable<Episode>>()), Times.Never());
        }

        [Test]
        public void should_go_on_when_the_studio_cannot_be_looked_up()
        {
            Mocker.GetMock<IProvideMovieInfo>().SetupGet(s => s.HasApiKey).Returns(true);
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetStudio(20)).Throws(new InvalidOperationException("down"));

            Subject.Execute(new Core.Tv.Commands.RefreshSeriesCommand(new List<int> { 5 }));

            _studio.Status.Should().NotBe(SeriesStatusType.Deleted);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_not_mark_an_unknown_studio_as_deleted()
        {
            Mocker.GetMock<IProvideMovieInfo>().SetupGet(s => s.HasApiKey).Returns(true);

            Subject.Execute(new Core.Tv.Commands.RefreshSeriesCommand(new List<int> { 5 }));

            _studio.Status.Should().NotBe(SeriesStatusType.Deleted);
        }
    }

    [TestFixture]
    public class ShouldRefreshMoviesOnlySiteFixture : TestBase<ShouldRefreshSeries>
    {
        [TestCase(5, false)]
        [TestCase(31, true)]
        public void should_only_refresh_movie_studios_once_a_month(int daysAgo, bool expected)
        {
            Subject.ShouldRefresh(new Series { MoviesOnly = true, Status = SeriesStatusType.Continuing, LastInfoSync = DateTime.UtcNow.AddDays(-daysAgo) }).Should().Be(expected);
        }

        [TestCase(true, 10, 12, false)]
        [TestCase(true, 10, 21, true)]
        [TestCase(true, 200, 48, false)]
        [TestCase(true, 200, 170, true)]
        [TestCase(false, 200, 12, true)]
        public void should_ask_theporndb_less_often(bool isUsingThePornDb, int lastAiredDaysAgo, int lastSyncHoursAgo, bool expected)
        {
            Mocker.GetMock<IMetadataSourceSelector>().SetupGet(s => s.IsUsingThePornDb).Returns(isUsingThePornDb);

            Subject.ShouldRefresh(new Series
            {
                Status = SeriesStatusType.Continuing,
                LastAired = DateTime.UtcNow.AddDays(-lastAiredDaysAgo),
                LastInfoSync = DateTime.UtcNow.AddHours(-lastSyncHoursAgo)
            }).Should().Be(expected);
        }
    }
}

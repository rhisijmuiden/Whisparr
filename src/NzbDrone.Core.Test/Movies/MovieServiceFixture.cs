using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Movies
{
    [TestFixture]
    public class MovieServiceFixture : CoreTest<MovieService>
    {
        private readonly string _rootFolder = @"C:\media".AsOsAgnostic();
        private MovieInfo _info;
        private Series _studio;
        private Episode _inserted;

        [SetUp]
        public void Setup()
        {
            _inserted = null;
            _info = new MovieInfo { TpdbId = 77, Title = "Foo Bar", ReleaseDate = new DateTime(2011, 5, 4, 0, 0, 0, DateTimeKind.Utc), Runtime = 120, Genres = new List<string> { "Drama" }, StudioTpdbId = 9, StudioTitle = "Studio Name" };
            _studio = new Series { Id = 5, TvdbId = 9, Title = "Studio Name", MoviesOnly = true };

            Mocker.GetMock<IProvideMovieInfo>().SetupGet(s => s.HasApiKey).Returns(true);
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetMovie(77)).Returns(_info);
            Mocker.GetMock<IRootFolderService>().Setup(s => s.All()).Returns(new List<RootFolder> { new RootFolder { Path = _rootFolder } });
            Mocker.GetMock<IQualityProfileService>().Setup(s => s.Exists(4)).Returns(true);
            Mocker.GetMock<IAddSeriesService>().Setup(s => s.AddSeries(It.IsAny<Series>())).Returns<Series>(s =>
            {
                s.Id = 6;
                return s;
            });
            Mocker.GetMock<IEpisodeService>().Setup(s => s.InsertMany(It.IsAny<List<Episode>>())).Callback<List<Episode>>(l => _inserted = l.Single());
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(5)).Returns(_studio);
        }

        private AddMovieOptions Options()
        {
            return new AddMovieOptions { RootFolderPath = _rootFolder, QualityProfileId = 4, Monitored = true };
        }

        private Episode GivenMovie(int fileId = 0)
        {
            var movie = new Episode { Id = 1, SeriesId = 5, TvdbId = 77, ItemType = EpisodeItemType.Movie, Title = "Old", EpisodeFileId = fileId, Monitored = true };

            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisode(1)).Returns(movie);
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetMovies()).Returns(new List<Episode> { movie });
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodesByFileId(fileId)).Returns(new List<Episode> { movie });
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(5)).Returns(new List<Episode>());

            return movie;
        }

        [Test]
        public void should_add_the_studio_for_its_movies_only()
        {
            Subject.AddMovie(77, Options());

            Mocker.GetMock<IAddSeriesService>().Verify(s => s.AddSeries(It.Is<Series>(x => x.TvdbId == 9 && x.Title == "Studio Name" && x.MoviesOnly && !x.Monitored && x.MonitorNewItems == NewItemMonitorTypes.None)), Times.Once());

            _inserted.SeriesId.Should().Be(6);
            _inserted.ItemType.Should().Be(EpisodeItemType.Movie);
            _inserted.TvdbId.Should().Be(77);
            _inserted.SeasonNumber.Should().Be(2011);
            _inserted.AirDate.Should().Be("2011-05-04");
            _inserted.Runtime.Should().Be(120);
            _inserted.Genres.Should().Equal("Drama");
            _inserted.Monitored.Should().BeTrue();
        }

        [Test]
        public void should_reuse_a_studio_that_is_in_the_library()
        {
            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByTvdbId(9)).Returns(_studio);

            Subject.AddMovie(77, new AddMovieOptions());

            _inserted.SeriesId.Should().Be(5);
            Mocker.GetMock<IAddSeriesService>().Verify(s => s.AddSeries(It.IsAny<Series>()), Times.Never());
        }

        [Test]
        public void should_refuse_a_movie_that_is_in_the_library()
        {
            Mocker.GetMock<IEpisodeService>().Setup(s => s.FindMovie(77)).Returns(new Episode { Title = "Foo Bar" });

            Assert.Throws<NzbDroneClientException>(() => Subject.AddMovie(77, Options())).StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        [Test]
        public void should_refuse_a_folder_that_is_not_a_root_folder()
        {
            var options = Options();
            options.RootFolderPath = @"C:\windows".AsOsAgnostic();

            Assert.Throws<NzbDroneClientException>(() => Subject.AddMovie(77, options)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            _inserted.Should().BeNull();
        }

        [Test]
        public void should_refuse_an_unknown_quality_profile()
        {
            var options = Options();
            options.QualityProfileId = 8;

            Assert.Throws<NzbDroneClientException>(() => Subject.AddMovie(77, options)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Test]
        public void should_refuse_an_unknown_movie_and_one_without_studio()
        {
            Assert.Throws<NzbDroneClientException>(() => Subject.AddMovie(78, Options())).StatusCode.Should().Be(HttpStatusCode.NotFound);

            _info.StudioTpdbId = 0;
            Assert.Throws<NzbDroneClientException>(() => Subject.AddMovie(77, Options())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Test]
        public void should_not_return_a_scene_as_movie()
        {
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisode(3)).Returns(new Episode { Id = 3 });

            Assert.Throws<ModelNotFoundException>(() => Subject.GetMovie(3));
            Assert.Throws<ModelNotFoundException>(() => Subject.SetMonitored(3, true));
            Assert.Throws<ModelNotFoundException>(() => Subject.DeleteMovie(3, true));
        }

        [Test]
        public void should_remove_an_empty_movie_studio_with_its_last_movie()
        {
            GivenMovie();

            Subject.DeleteMovie(1, false);

            Mocker.GetMock<IEpisodeService>().Verify(s => s.DeleteMany(It.Is<List<Episode>>(l => l.Single().Id == 1)), Times.Once());
            Mocker.GetMock<ISeriesService>().Verify(s => s.DeleteSeries(It.Is<List<int>>(l => l.Single() == 5), false, false), Times.Once());
        }

        [Test]
        public void should_keep_a_normal_site()
        {
            GivenMovie();
            _studio.MoviesOnly = false;

            Subject.DeleteMovie(1, false);

            Mocker.GetMock<ISeriesService>().Verify(s => s.DeleteSeries(It.IsAny<List<int>>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_only_delete_the_file_when_asked(bool deleteFiles)
        {
            GivenMovie(3);
            var file = new EpisodeFile { Id = 3 };
            Mocker.GetMock<IMediaFileService>().Setup(s => s.Get(3)).Returns(file);

            Subject.DeleteMovie(1, deleteFiles);

            Mocker.GetMock<IDeleteMediaFiles>().Verify(s => s.DeleteEpisodeFile(_studio, file), deleteFiles ? Times.Once() : Times.Never());
            Mocker.GetMock<IMediaFileService>().Verify(s => s.Delete(file, DeleteMediaFileReason.NoLinkedEpisodes), deleteFiles ? Times.Never() : Times.Once());
        }

        [Test]
        public void should_refresh_the_metadata_but_keep_file_and_monitored()
        {
            var movie = GivenMovie(3);

            Subject.Execute(new RefreshMoviesCommand());

            Mocker.GetMock<IEpisodeService>().Verify(s => s.UpdateEpisode(movie), Times.Once());
            movie.Title.Should().Be("Foo Bar");
            movie.Genres.Should().Equal("Drama");
            movie.EpisodeFileId.Should().Be(3);
            movie.Monitored.Should().BeTrue();
        }

        [Test]
        public void should_store_an_empty_list_when_there_are_no_genres()
        {
            var movie = GivenMovie();
            movie.Genres = new List<string> { "Old" };
            _info.Genres = null;

            Subject.Execute(new RefreshMoviesCommand());

            movie.Genres.Should().NotBeNull().And.BeEmpty();
        }

        [Test]
        public void should_keep_a_movie_that_is_gone_at_theporndb()
        {
            GivenMovie();
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetMovie(77)).Returns((MovieInfo)null);

            Subject.Execute(new RefreshMoviesCommand());

            Mocker.GetMock<IEpisodeService>().Verify(s => s.DeleteMany(It.IsAny<List<Episode>>()), Times.Never());
            Mocker.GetMock<IEpisodeService>().Verify(s => s.UpdateEpisode(It.IsAny<Episode>()), Times.Never());
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_stop_refreshing_when_theporndb_is_down()
        {
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetMovies()).Returns(Enumerable.Range(1, 10).Select(i => new Episode { Id = i, TvdbId = i, ItemType = EpisodeItemType.Movie }).ToList());
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetMovie(It.IsAny<int>())).Throws(new Exception("down"));

            Subject.Execute(new RefreshMoviesCommand());

            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.GetMovie(It.IsAny<int>()), Times.Exactly(3));
            ExceptionVerification.ExpectedErrors(3);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_give_a_studio_its_own_folder_when_another_site_has_the_same_name()
        {
            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByTitleSlug("studio-name")).Returns(new Series { Id = 8, Title = "Studio Name" });

            Subject.AddMovie(77, Options());

            Mocker.GetMock<IAddSeriesService>().Verify(s => s.AddSeries(It.Is<Series>(x => x.Title == "Studio Name (9)" && x.TitleSlug == "studio-name-9")), Times.Once());
        }
    }
}

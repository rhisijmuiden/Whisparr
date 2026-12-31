using System.Collections.Generic;
using System.Net;
using FluentAssertions;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.MetadataSource.SiteCatalog;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;
using Whisparr.Api.V3.Movies;
using BadRequestException = Whisparr.Http.REST.BadRequestException;

namespace NzbDrone.Api.Test.v3.Movies
{
    [TestFixture]
    public class MovieControllerFixture : TestBase<MovieController>
    {
        private Episode _movie;

        [SetUp]
        public void Setup()
        {
            _movie = new Episode { Id = 21, SeriesId = 5, TvdbId = 77, ItemType = EpisodeItemType.Movie, Title = "Foo Bar", SeasonNumber = 2011 };

            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(It.IsAny<IEnumerable<int>>())).Returns(new List<Core.Tv.Series> { new Core.Tv.Series { Id = 5, TvdbId = 9, Title = "Studio", Path = "/movies/Studio" } });
            Mocker.GetMock<IProvideMovieInfo>().SetupGet(s => s.HasApiKey).Returns(true);
            GivenStudioLanguages(new Dictionary<int, string>());
            Subject.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        }

        private void GivenStudioLanguages(Dictionary<int, string> languages)
        {
            Mocker.GetMock<ISiteCatalogService>().Setup(s => s.GetLanguages(It.IsAny<IEnumerable<int>>())).Returns(languages);
        }

        private void GivenFile(params string[] audioLanguages)
        {
            _movie.EpisodeFileId = 12;

            var file = new EpisodeFile { Id = 12, RelativePath = "a.mkv", MediaInfo = audioLanguages == null ? null : new MediaInfoModel { AudioLanguages = new List<string>(audioLanguages) } };
            Mocker.GetMock<IMediaFileService>().Setup(s => s.GetFiles(It.IsAny<IEnumerable<int>>())).Returns(new List<EpisodeFile> { file });
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_add_a_movie(bool search)
        {
            AddMovieOptions options = null;
            Mocker.GetMock<IMovieService>().Setup(s => s.AddMovie(77, It.IsAny<AddMovieOptions>())).Callback<int, AddMovieOptions>((i, o) => options = o).Returns(_movie);

            var result = Subject.AddMovie(new AddMovieResource { TpdbId = 77, QualityProfileId = 4, RootFolderPath = "/movies", Monitored = true, SearchForMovie = search }).Result as CreatedResult;

            result.StatusCode.Should().Be(201);
            result.Location.Should().Be("/api/v3/movie/21");
            result.Value.Should().BeOfType<MovieResource>().Which.TpdbId.Should().Be(77);
            options.Should().BeEquivalentTo(new AddMovieOptions { QualityProfileId = 4, RootFolderPath = "/movies", Monitored = true });
            Mocker.GetMock<IManageCommandQueue>().Verify(s => s.Push(It.IsAny<EpisodeSearchCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()), Times.Exactly(search ? 1 : 0));
        }

        [Test]
        public void should_refuse_a_request_without_movie()
        {
            Assert.Throws<ValidationException>(() => Subject.AddMovie(null));
            Assert.Throws<ValidationException>(() => Subject.AddMovie(new AddMovieResource()));
        }

        [TestCase(HttpStatusCode.Conflict)]
        [TestCase(HttpStatusCode.BadRequest)]
        [TestCase(HttpStatusCode.NotFound)]
        public void should_pass_on_why_a_movie_cannot_be_added(HttpStatusCode status)
        {
            Mocker.GetMock<IMovieService>().Setup(s => s.AddMovie(77, It.IsAny<AddMovieOptions>())).Throws(new NzbDroneClientException(status, "No"));

            Assert.Throws<NzbDroneClientException>(() => Subject.AddMovie(new AddMovieResource { TpdbId = 77 })).StatusCode.Should().Be(status);
        }

        [Test]
        public void should_answer_not_found_for_something_that_is_not_a_movie()
        {
            Mocker.GetMock<IMovieService>().Setup(s => s.SetMonitored(3, true)).Throws(new ModelNotFoundException(typeof(Episode), 3));
            Mocker.GetMock<IMovieService>().Setup(s => s.DeleteMovie(3, false)).Throws(new ModelNotFoundException(typeof(Episode), 3));

            Subject.UpdateMovie(3, new UpdateMovieResource { Monitored = true }).Result.Should().BeOfType<NotFoundResult>();
            Subject.DeleteMovie(3).Should().BeOfType<NotFoundResult>();
            Assert.Throws<BadRequestException>(() => Subject.UpdateMovie(3, null));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_only_delete_files_when_asked(bool deleteFiles)
        {
            Subject.DeleteMovie(21, deleteFiles).Should().BeOfType<OkResult>();

            Mocker.GetMock<IMovieService>().Verify(s => s.DeleteMovie(21, deleteFiles), Times.Once());
        }

        [Test]
        public void should_show_the_library_movie_in_search_results()
        {
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovies()).Returns(new List<Episode> { _movie });
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.Search("foo")).Returns(new List<MovieInfo> { new MovieInfo { TpdbId = 77, Title = "Foo Bar" }, new MovieInfo { TpdbId = 78, Title = "Foo Bar 2" } });

            var result = Subject.Lookup(" foo ");

            result.Should().HaveCount(2);
            result[0].Id.Should().Be(21);
            result[1].Id.Should().Be(0);
        }

        [Test]
        public void should_say_that_searching_needs_a_key()
        {
            Mocker.GetMock<IProvideMovieInfo>().SetupGet(s => s.HasApiKey).Returns(false);

            Assert.Throws<NzbDroneClientException>(() => Subject.Lookup("foo")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Test]
        public void should_list_movies_with_their_files()
        {
            _movie.EpisodeFileId = 12;
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovies()).Returns(new List<Episode> { _movie });
            Mocker.GetMock<IMediaFileService>().Setup(s => s.GetFiles(It.IsAny<IEnumerable<int>>())).Returns(new List<EpisodeFile> { new EpisodeFile { Id = 12, Size = 100, RelativePath = "a.mkv" } });

            Subject.GetMovies().Should().ContainSingle().Which.HasFile.Should().BeTrue();
        }

        [Test]
        public void should_give_genres_and_the_languages_of_the_file()
        {
            GivenFile("eng", "und", "", "en", "ger");
            GivenStudioLanguages(new Dictionary<int, string> { { 9, "fr" } });
            _movie.Genres = new List<string> { "Drama" };
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovies()).Returns(new List<Episode> { _movie });

            var movie = Subject.GetMovies()[0];

            movie.Genres.Should().Equal("Drama");
            movie.Languages.Should().Equal("en", "de");
            movie.LanguageSource.Should().Be("file");
        }

        [TestCase(null)]
        [TestCase("und")]
        public void should_fall_back_to_the_language_of_the_studio(string audioLanguage)
        {
            GivenFile(audioLanguage == null ? null : new[] { audioLanguage });
            GivenStudioLanguages(new Dictionary<int, string> { { 9, "fr" } });
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovies()).Returns(new List<Episode> { _movie });

            var movie = Subject.GetMovies()[0];

            movie.Languages.Should().Equal("fr");
            movie.LanguageSource.Should().Be("studio");
        }

        [Test]
        public void should_leave_an_unknown_language_empty()
        {
            _movie.Genres = null;
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovies()).Returns(new List<Episode> { _movie });

            var movie = Subject.GetMovies()[0];

            movie.Genres.Should().BeEmpty();
            movie.Languages.Should().BeEmpty();
            movie.LanguageSource.Should().BeNull();
        }

        [Test]
        public void should_ask_the_studio_languages_of_a_list_once()
        {
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovies()).Returns(new List<Episode> { _movie, new Episode { Id = 22, SeriesId = 5, TvdbId = 78, ItemType = EpisodeItemType.Movie } });

            Subject.GetMovies().Should().HaveCount(2);

            Mocker.GetMock<ISiteCatalogService>().Verify(s => s.GetLanguages(It.IsAny<IEnumerable<int>>()), Times.Once());
            Mocker.GetMock<ISiteCatalogService>().Verify(s => s.GetEntries(It.IsAny<IEnumerable<int>>()), Times.Never());
        }

        [Test]
        public void should_give_genres_and_studio_language_of_search_results()
        {
            GivenStudioLanguages(new Dictionary<int, string> { { 9, "fr" } });
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovies()).Returns(new List<Episode>());
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.Search("foo")).Returns(new List<MovieInfo>
            {
                new MovieInfo { TpdbId = 77, Title = "Foo", StudioTpdbId = 9, Genres = new List<string> { "Drama" } },
                new MovieInfo { TpdbId = 78, Title = "Foo 2" }
            });

            var result = Subject.Lookup("foo");

            result[0].Genres.Should().Equal("Drama");
            result[0].Languages.Should().Equal("fr");
            result[0].LanguageSource.Should().Be("studio");
            result[1].Genres.Should().BeEmpty();
            result[1].Languages.Should().BeEmpty();
            result[1].LanguageSource.Should().BeNull();
        }
    }
}

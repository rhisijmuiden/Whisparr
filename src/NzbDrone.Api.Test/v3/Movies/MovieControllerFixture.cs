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
using NzbDrone.Core.Messaging.Commands;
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
            Subject.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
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
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Movies
{
    [TestFixture]
    public class MovieMatchServiceFixture : CoreTest<MovieMatchService>
    {
        private readonly string _root = @"C:\watch".AsOsAgnostic();
        private Series _studio;
        private List<Episode> _library;

        [SetUp]
        public void Setup()
        {
            _studio = new Series { Id = 5, Title = "Studio Name" };
            _library = new List<Episode>();

            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetMovies()).Returns(() => _library);
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(It.IsAny<IEnumerable<int>>())).Returns(new List<Series> { _studio });
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(5)).Returns(_studio);

            Mocker.GetMock<IProvideMovieInfo>().SetupGet(s => s.HasApiKey).Returns(true);
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.Search(It.IsAny<string>())).Returns(new List<MovieInfo>());
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.Parse(It.IsAny<string>())).Returns(new List<MovieInfo>());
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.FindByOsHash(It.IsAny<string>())).Returns(new List<MovieInfo>());
            GivenRuntime(120);
        }

        private Episode GivenMovie(string title, int year, int runtime = 0)
        {
            var movie = new Episode { Id = _library.Count + 1, TvdbId = _library.Count + 100, SeriesId = 5, ItemType = EpisodeItemType.Movie, Title = title, SeasonNumber = year, Runtime = runtime };
            _library.Add(movie);

            return movie;
        }

        private void GivenRuntime(int minutes)
        {
            Mocker.GetMock<IVideoFileInfoReader>().Setup(s => s.GetRunTime(It.IsAny<string>())).Returns(TimeSpan.FromMinutes(minutes));
        }

        private string GivenPath(params string[] parts)
        {
            var path = Path.Combine(new[] { _root }.Concat(parts).ToArray());
            var folder = Path.GetDirectoryName(path);

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(folder)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetFiles(folder, false)).Returns(new[] { path });

            return path;
        }

        private static MovieInfo Info(string title, int year, int runtime = 0, int id = 500)
        {
            return new MovieInfo { TpdbId = id, Title = title, ReleaseDate = new DateTime(year, 1, 1), Runtime = runtime, StudioTpdbId = 9, StudioTitle = "Other Studio" };
        }

        private MovieMatch MatchLibrary(string path, int? runtime = null)
        {
            return Subject.MatchLibrary(path, Subject.GetLibrary(), runtime == null ? null : TimeSpan.FromMinutes(runtime.Value));
        }

        [Test]
        public void should_match_a_release_with_a_movie_of_the_library()
        {
            GivenMovie("Foo Bar", 2011);
            var second = GivenMovie("Foo Bar 2", 2012);

            Subject.MatchRelease("Foo.Bar.2.2012.XXX.1080p.WEB-DL-GRP", Subject.GetLibrary()).Movie.Should().Be(second);
        }

        [TestCase("Foo.Bar.3.2012.XXX.1080p")]
        [TestCase("Site.24.05.01.Foo.Bar.XXX.1080p.MP4-GRP")]
        [TestCase("")]
        public void should_not_match_other_releases(string title)
        {
            GivenMovie("Foo Bar", 2011);

            Subject.MatchRelease(title, Subject.GetLibrary()).Should().BeNull();
        }

        [TestCase(2010, true)]
        [TestCase(2012, true)]
        [TestCase(2013, false)]
        [TestCase(2008, false)]
        public void should_allow_a_year_difference_of_one(int year, bool expected)
        {
            var movie = GivenMovie("Foo Bar", 2011);
            var match = MatchLibrary(GivenPath($"Foo.Bar.{year}.mp4"));

            (match.Match != null).Should().Be(expected);

            if (!expected)
            {
                match.Candidates.Single().Movie.Should().Be(movie, "it is still offered for review");
            }
        }

        [Test]
        public void should_prefer_the_same_year_over_the_year_after()
        {
            GivenMovie("Foo Bar", 2011);
            var remake = GivenMovie("Foo Bar", 2012);

            MatchLibrary(GivenPath("Foo.Bar.2012.mp4")).Match.Movie.Should().Be(remake);
        }

        [Test]
        public void should_not_choose_between_two_movies_with_the_same_title()
        {
            GivenMovie("Foo Bar", 2005);
            GivenMovie("Foo Bar", 2015);

            var match = MatchLibrary(GivenPath("Foo Bar.mp4"));

            match.Match.Should().BeNull();
            match.Candidates.Should().HaveCount(2);
        }

        [Test]
        public void should_choose_between_two_movies_by_length()
        {
            GivenMovie("Foo Bar", 2005, 60);
            var other = GivenMovie("Foo Bar", 2015, 121);

            MatchLibrary(GivenPath("Foo Bar.mp4"), 120).Match.Movie.Should().Be(other);
        }

        [TestCase(30, false)]
        [TestCase(110, true)]
        public void should_not_match_when_the_length_is_wrong(int minutes, bool expected)
        {
            GivenMovie("Foo Bar", 2011, 120);

            (MatchLibrary(GivenPath("Foo.Bar.2011.mp4"), minutes).Match != null).Should().Be(expected);
        }

        [Test]
        public void should_skip_the_length_when_the_movie_has_none()
        {
            GivenMovie("Foo Bar", 2011);

            MatchLibrary(GivenPath("Foo.Bar.2011.mp4"), 25).Match.Should().NotBeNull();
        }

        [Test]
        public void should_want_more_than_a_title_of_one_word()
        {
            GivenMovie("Pirates", 2005);

            MatchLibrary(GivenPath("Pirates.mp4"), 120).Match.Should().BeNull();
            MatchLibrary(GivenPath("Pirates.2005.mp4"), 120).Match.Should().NotBeNull();
            MatchLibrary(GivenPath("Studio Name - Pirates.mp4"), 120).Match.Should().NotBeNull();
        }

        [Test]
        public void should_use_the_folder_name_when_the_file_name_says_nothing()
        {
            GivenMovie("Foo Bar", 2011);

            MatchLibrary(GivenPath("Foo.Bar.2011.1080p", "abc123.mp4")).Match.Should().NotBeNull();
        }

        [Test]
        public void should_not_use_the_folder_name_when_there_are_more_videos()
        {
            GivenMovie("Foo Bar", 2011);
            var path = GivenPath("Foo.Bar.2011.1080p", "scene1.mp4");
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetFiles(Path.GetDirectoryName(path), false)).Returns(new[] { path, path.Replace("scene1", "scene2") });

            MatchLibrary(path).Match.Should().BeNull();
        }

        [Test]
        public void should_trust_the_hash_first()
        {
            Mocker.GetMock<IVideoHashService>().Setup(s => s.TryComputeHash(It.IsAny<string>())).Returns("abc");
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.FindByOsHash("abc")).Returns(new List<MovieInfo> { Info("Whatever", 2011) });

            var match = Subject.MatchAnywhere(GivenPath("random.mp4"), _root);

            match.MatchedBy.Should().Be(MovieMatch.ByHash);
            match.Match.Info.TpdbId.Should().Be(500);
        }

        [Test]
        public void should_find_the_library_row_of_a_movie_found_online()
        {
            var movie = GivenMovie("Foo Bar", 2011);
            Mocker.GetMock<IEpisodeService>().Setup(s => s.FindMovie(500)).Returns(movie);
            Mocker.GetMock<IVideoHashService>().Setup(s => s.TryComputeHash(It.IsAny<string>())).Returns("abc");
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.FindByOsHash("abc")).Returns(new List<MovieInfo> { Info("Foo Bar", 2011) });

            Subject.MatchAnywhere(GivenPath("random.mp4"), _root).Match.Movie.Should().Be(movie);
        }

        [Test]
        public void should_search_online_when_the_library_does_not_have_it()
        {
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.Parse("foo bar 2 2011")).Returns(new List<MovieInfo> { Info("Foo Bar 2", 2011), Info("Foo Bar", 2010, id: 501) });

            var match = Subject.MatchAnywhere(GivenPath("Foo.Bar.2.2011.DVDRip.mp4"), _root);

            match.Match.Info.TpdbId.Should().Be(500);
            match.MatchedBy.Should().Be(MovieMatch.ByTitle);
        }

        [Test]
        public void should_only_offer_a_search_result_that_is_not_exact()
        {
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.Search(It.IsAny<string>())).Returns(new List<MovieInfo> { Info("Foo Bar Baz Again", 2011) });

            var match = Subject.MatchAnywhere(GivenPath("Foo.Bar.Baz.2011.mp4"), _root);

            match.Match.Should().BeNull();
            match.Candidates.Should().ContainSingle();
        }

        [Test]
        public void should_report_that_the_lookup_failed()
        {
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.Parse(It.IsAny<string>())).Throws(new Exception("down"));

            var match = Subject.MatchAnywhere(GivenPath("Foo.Bar.2011.mp4"), _root);

            match.Match.Should().BeNull();
            match.LookupError.Should().Be("down");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_not_ask_about_short_videos_and_scenes()
        {
            GivenRuntime(8);
            Subject.MatchAnywhere(GivenPath("Foo.Bar.2011.mp4"), _root);

            GivenRuntime(30);
            Subject.MatchAnywhere(GivenPath("Site.24.05.01.Foo.Bar.mp4"), _root);

            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.Parse(It.IsAny<string>()), Times.Never());
            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.Search(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_still_match_the_library_without_an_api_key()
        {
            GivenMovie("Foo Bar", 2011);
            Mocker.GetMock<IProvideMovieInfo>().SetupGet(s => s.HasApiKey).Returns(false);

            Subject.MatchAnywhere(GivenPath("Foo.Bar.2011.mp4"), _root).Match.Should().NotBeNull();
            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.FindByOsHash(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_not_ignore_a_movie_of_unknown_length_with_the_same_title()
        {
            GivenMovie("Foo Bar", 2005, 120);
            GivenMovie("Foo Bar", 2015);

            var match = MatchLibrary(GivenPath("Foo Bar.mp4"), 120);

            match.Match.Should().BeNull("it can be either of them");
            match.Candidates.Should().HaveCount(2);
        }

        [TestCase(0, false)]
        [TestCase(120, true)]
        public void should_want_the_right_length_when_the_file_names_a_performer(int movieRuntime, bool expected)
        {
            GivenMovie("Foo Bar", 2011, movieRuntime).Actors = new List<Actor> { new Actor { Name = "Jane Doe" } };

            var match = MatchLibrary(GivenPath("Foo Bar - Jane Doe (2011).mp4"), 120);

            (match.Match != null).Should().Be(expected);
            (match.Match ?? match.Candidates.Single()).Title.Should().Be("Foo Bar");
        }

        [Test]
        public void should_want_more_than_a_folder_name()
        {
            GivenMovie("Foo Bar", 2011);

            var match = MatchLibrary(GivenPath("Foo Bar", "abc123.mp4"), 120);

            match.Match.Should().BeNull();
            match.Candidates.Should().ContainSingle();
        }

        [Test]
        public void should_ignore_a_long_list_as_answer_to_a_hash()
        {
            Mocker.GetMock<IVideoHashService>().Setup(s => s.TryComputeHash(It.IsAny<string>())).Returns("abc");
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.FindByOsHash("abc")).Returns(Enumerable.Range(1, 25).Select(i => Info($"Movie {i}", 2011, id: i)).ToList());

            var match = Subject.MatchAnywhere(GivenPath("random thing.mp4"), _root);

            match.Match.Should().BeNull();
            match.Candidates.Should().BeEmpty();
        }

        [Test]
        public void should_not_ask_twice_about_a_file_nobody_knows()
        {
            var path = GivenPath("Foo.Bar.2011.mp4");

            Subject.MatchAnywhere(path, _root);
            Subject.MatchAnywhere(path, _root);

            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.Search(It.IsAny<string>()), Times.Once(), "the name of the watch folder is no title");

            GivenMovie("Foo Bar", 2011);
            Subject.MatchAnywhere(path, _root).Match.Should().NotBeNull("the library is always looked at");
        }

        [Test]
        public void should_stop_asking_for_a_while_after_three_failures()
        {
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.Search(It.IsAny<string>())).Throws(new InvalidOperationException("status 429"));

            for (var i = 0; i < 6; i++)
            {
                Subject.MatchAnywhere(GivenPath($"Foo.Bar.{i + 2}.2011.mp4"), _root).LookupError.Should().Be("status 429");
            }

            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.Search(It.IsAny<string>()), Times.Exactly(3));
            ExceptionVerification.ExpectedWarns(4);
        }
    }
}

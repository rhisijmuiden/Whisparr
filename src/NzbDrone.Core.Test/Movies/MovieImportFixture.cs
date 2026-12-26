using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.MediaFiles.EpisodeImport.Aggregation.Aggregators;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Movies
{
    [TestFixture]
    public class MovieAggregateEpisodesFixture : CoreTest<AggregateEpisodes>
    {
        private readonly Episode _scene = new Episode { Id = 2, SeriesId = 5, TvdbId = 77, Title = "Some Scene", AirDate = "2011-05-04", SeasonNumber = 2011 };

        [SetUp]
        public void Setup()
        {
            Mocker.SetConstant<IMovieMatchService>(Mocker.Resolve<MovieMatchService>());
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(5)).Returns(new List<Episode> { _scene, MovieTestData.Movie() });
        }

        private static LocalEpisode Local(string name)
        {
            return new LocalEpisode { Path = Path.Combine(@"C:\watch".AsOsAgnostic(), name), Series = MovieTestData.Studio() };
        }

        [Test]
        public void should_match_a_movie_of_the_studio()
        {
            var local = Subject.Aggregate(Local("Foo.Bar.2.2011.1080p.WEB-DL.mp4"), null);

            local.Episodes.Single().Id.Should().Be(1);
            local.EpisodeMatchedBy.Should().Be(MovieMatch.ByTitle);
            local.FileEpisodeInfo.Quality.Quality.Resolution.Should().Be(1080);
        }

        [TestCase("Foo.Bar.2011.1080p.mp4")]
        [TestCase("Foo.Bar.3.2011.1080p.mp4")]
        public void should_not_match_another_volume(string name)
        {
            Subject.Aggregate(Local(name), null).Episodes.Should().NotContain(e => e.IsMovie);
        }

        [Test]
        public void should_try_scenes_first()
        {
            _scene.Title = "Foo Bar 2";

            Subject.Aggregate(Local("Studio Name - Foo Bar 2.mp4"), null).Episodes.Should().NotContain(e => e.IsMovie);
            _scene.Title = "Some Scene";
        }

        [Test]
        public void should_use_the_movie_that_was_grabbed()
        {
            var local = Local("a1b2c3.mp4");
            local.DownloadItem = new DownloadClientItem { DownloadId = "35238" };

            Mocker.GetMock<ITrackedDownloadService>()
                  .Setup(s => s.Find("35238"))
                  .Returns(new TrackedDownload { RemoteEpisode = new RemoteEpisode { Series = local.Series, Episodes = new List<Episode> { MovieTestData.Movie() } } });

            Subject.Aggregate(local, local.DownloadItem).Episodes.Single().Id.Should().Be(1);
        }

        [Test]
        public void should_not_import_every_video_of_a_grabbed_movie_as_the_movie()
        {
            var local = Local("bonus.mp4");
            local.OtherVideoFiles = true;
            local.DownloadItem = new DownloadClientItem { DownloadId = "35238" };

            Mocker.GetMock<ITrackedDownloadService>()
                  .Setup(s => s.Find("35238"))
                  .Returns(new TrackedDownload { RemoteEpisode = new RemoteEpisode { Series = local.Series, Episodes = new List<Episode> { MovieTestData.Movie() } } });

            Subject.Aggregate(local, local.DownloadItem).Episodes.Should().BeEmpty();
        }
    }

    [TestFixture]
    public class MovieDetectSampleFixture : CoreTest<DetectSample>
    {
        // Movie length and video length in minutes. A length of 0 is unknown.
        [TestCase(120, 118, DetectSampleResult.NotSample)]
        [TestCase(120, 30, DetectSampleResult.Sample)]
        [TestCase(0, 118, DetectSampleResult.NotSample)]
        [TestCase(0, 1, DetectSampleResult.Sample)]
        public void should_compare_with_the_length_of_the_movie(int movieMinutes, int videoMinutes, DetectSampleResult expected)
        {
            var movie = MovieTestData.Movie();
            movie.Runtime = movieMinutes;

            var local = new LocalEpisode
            {
                Path = @"C:\watch\movie.mkv".AsOsAgnostic(),
                Series = MovieTestData.Studio(),
                Episodes = new List<Episode> { movie },
                MediaInfo = new MediaInfoModel { RunTime = TimeSpan.FromMinutes(videoMinutes) }
            };

            Subject.IsSample(local).Should().Be(expected);
        }
    }

    [TestFixture]
    public class MovieFileNameFixture : CoreTest<FileNameBuilder>
    {
        private NamingConfig _namingConfig;
        private Series _studio;
        private Episode _movie;
        private EpisodeFile _file;

        [SetUp]
        public void Setup()
        {
            _namingConfig = new NamingConfig { RenameEpisodes = true, ReplaceIllegalCharacters = true, StandardEpisodeFormat = NamingConfig.Default.StandardEpisodeFormat, MovieFormat = NamingConfig.Default.MovieFormat };
            _studio = MovieTestData.Studio();
            _studio.Title = "Studio Name (Network)";
            _studio.Path = @"C:\media\Studio Name".AsOsAgnostic();
            _movie = MovieTestData.Movie();
            _file = new EpisodeFile { Id = 1, Quality = new QualityModel(Quality.Bluray1080p), RelativePath = "original.mkv", SceneName = "Foo.Bar.2.2011-GRP", ReleaseGroup = "GRP" };

            Mocker.GetMock<INamingConfigService>().Setup(s => s.GetConfig()).Returns(_namingConfig);
            Mocker.GetMock<IQualityDefinitionService>().Setup(s => s.Get(It.IsAny<Quality>())).Returns<Quality>(q => Quality.DefaultQualityDefinitions.First(d => d.Quality == q));
        }

        private string Build()
        {
            return Subject.BuildFilePath(new List<Episode> { _movie }, _studio, _file, ".mkv");
        }

        [Test]
        public void should_put_movies_in_their_own_folder()
        {
            Build().Should().Be(Path.Combine(_studio.Path, "Movies", "Foo Bar 2 (2011) [Bluray-1080p].mkv"));
        }

        [Test]
        public void should_leave_out_an_unknown_year()
        {
            _movie.SeasonNumber = 1;
            _movie.AirDate = null;

            Path.GetFileName(Build()).Should().Be("Foo Bar 2 [Bluray-1080p].mkv");
        }

        [Test]
        public void should_support_all_tokens()
        {
            _movie.Title = "Foo's Bar: 2";
            _namingConfig.MovieFormat = "{Studio} - {Movie CleanTitle} - {Release Year} - {Release Group}";

            Path.GetFileName(Build()).Should().Be("Studio Name - Foos Bar 2 - 2011 - GRP.mkv");
        }

        [Test]
        public void should_fall_back_to_the_default_format()
        {
            _namingConfig.MovieFormat = null;

            Path.GetFileName(Build()).Should().Be("Foo Bar 2 (2011) [Bluray-1080p].mkv");
        }

        [Test]
        public void should_keep_name_and_folder_when_renaming_is_off()
        {
            _namingConfig.RenameEpisodes = false;

            Path.GetDirectoryName(Build()).Should().Be(_studio.Path);
        }

        [Test]
        public void should_not_change_the_folder_of_scenes()
        {
            _movie.ItemType = EpisodeItemType.Scene;

            Path.GetDirectoryName(Build()).Should().NotContain("Movies");
        }

        [TestCase("{Movie Title}", true)]
        [TestCase("{Studio} {Movie CleanTitle}", true)]
        [TestCase("{Original Title}", true)]
        [TestCase("", true)]
        [TestCase("{Studio} {Release Year}", false)]
        public void should_validate_the_format(string format, bool expected)
        {
            var validator = new FluentValidation.InlineValidator<NamingConfig>();
            validator.RuleFor(c => c.MovieFormat).ValidMovieFormat();

            validator.Validate(new NamingConfig { MovieFormat = format }).IsValid.Should().Be(expected);
        }
    }
}

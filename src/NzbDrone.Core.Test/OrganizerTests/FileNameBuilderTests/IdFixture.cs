using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NUnit.Framework.Internal;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.OrganizerTests.FileNameBuilderTests
{
    [TestFixture]
    public class IdFixture : CoreTest<FileNameBuilder>
    {
        private Series _series;
        private NamingConfig _namingConfig;

        [SetUp]
        public void Setup()
        {
            _series = Builder<Series>
                      .CreateNew()
                      .With(s => s.Title = "Series Title")
                      .With(s => s.TvdbId = 12345)
                      .Build();

            _namingConfig = NamingConfig.Default;

            Mocker.GetMock<INamingConfigService>()
                  .Setup(c => c.GetConfig()).Returns(_namingConfig);
        }

        [Test]
        public void should_add_tvdb_id()
        {
            _namingConfig.SeriesFolderFormat = "{Site Title} ({TpdbId})";

            Subject.GetSeriesFolder(_series)
                   .Should().Be($"Series Title ({_series.TvdbId})");
        }

        [Test]
        public void should_only_use_the_name_for_the_folder_of_a_performer()
        {
            _namingConfig.SeriesFolderFormat = "{Site Title} ({TpdbId})";
            _series.Title = "Jane Doe";
            _series.PerformerId = "jane-id";

            Subject.GetSeriesFolder(_series).Should().Be("Jane Doe");
        }

        [Test]
        public void should_use_the_site_of_the_scene_in_the_file_name()
        {
            _namingConfig.RenameEpisodes = true;
            _namingConfig.StandardEpisodeFormat = "{Site Title} - {Release-Date} - {Episode Title}";
            _series.Title = "Jane Doe";
            _series.PerformerId = "jane-id";

            var scene = new Episode { SiteId = 7, SiteTitle = "Blue Site", Title = "Summer Rain", AirDate = "2024-05-01", SeasonNumber = 2024 };
            var file = new EpisodeFile { Quality = new QualityModel(Quality.HDTV720p), ReleaseGroup = "GRP" };

            Mocker.GetMock<IQualityDefinitionService>()
                  .Setup(v => v.Get(Moq.It.IsAny<Quality>()))
                  .Returns<Quality>(v => Quality.DefaultQualityDefinitions.First(c => c.Quality == v));

            Subject.BuildFileName(new List<Episode> { scene }, _series, file).Should().Be("Blue Site - 2024-05-01 - Summer Rain");
        }
    }
}

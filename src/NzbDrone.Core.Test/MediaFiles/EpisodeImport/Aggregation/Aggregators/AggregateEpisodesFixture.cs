using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaFiles.EpisodeImport.Aggregation.Aggregators;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.EpisodeImport.Aggregation.Aggregators
{
    [TestFixture]
    public class AugmentEpisodesFixture : CoreTest<AggregateEpisodes>
    {
        private Series _series;

        [SetUp]
        public void Setup()
        {
            _series = Builder<Series>.CreateNew().Build();

            var augmenters = new List<Mock<IAggregateLocalEpisode>>
                             {
                                 new Mock<IAggregateLocalEpisode>()
                             };

            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetEpisodes(It.IsAny<ParsedEpisodeInfo>(), _series, It.IsAny<bool>(), null))
                  .Returns(Builder<Episode>.CreateListOfSize(1).BuildList());

            Mocker.SetConstant(augmenters.Select(c => c.Object));
        }

        [Test]
        public void should_not_use_folder_for_full_season()
        {
            var fileEpisodeInfo = Parser.Parser.ParseTitle("Series.Title.23.01.15");
            var folderEpisodeInfo = Parser.Parser.ParseTitle("Series.Title.2023");
            var localEpisode = new LocalEpisode
                               {
                                   FileEpisodeInfo = fileEpisodeInfo,
                                   FolderEpisodeInfo = folderEpisodeInfo,
                                   Path = @"C:\Test\Unsorted TV\Series.Title.2023\Series.Title.23.01.15.mkv".AsOsAgnostic(),
                                   Series = _series
                               };

            Subject.Aggregate(localEpisode, null);

            Mocker.GetMock<IParsingService>()
                  .Verify(v => v.GetEpisodes(fileEpisodeInfo, _series, localEpisode.SceneSource, null), Times.Once());
        }

        [Test]
        public void should_not_use_folder_when_it_contains_more_than_one_valid_video_file()
        {
            var fileEpisodeInfo = Parser.Parser.ParseTitle("Series.Title.23.01.15");
            var folderEpisodeInfo = Parser.Parser.ParseTitle("Series.Title.2023");
            var localEpisode = new LocalEpisode
            {
                FileEpisodeInfo = fileEpisodeInfo,
                FolderEpisodeInfo = folderEpisodeInfo,
                Path = @"C:\Test\Unsorted TV\Series.Title.2023\Series.Title.23.01.15.mkv".AsOsAgnostic(),
                Series = _series,
                OtherVideoFiles = true
            };

            Subject.Aggregate(localEpisode, null);

            Mocker.GetMock<IParsingService>()
                  .Verify(v => v.GetEpisodes(fileEpisodeInfo, _series, localEpisode.SceneSource, null), Times.Once());
        }

        [Test]
        public void should_not_use_folder_name_if_file_name_is_scene_name()
        {
            var fileEpisodeInfo = Parser.Parser.ParseTitle("Series.Title.23.01.15");
            var folderEpisodeInfo = Parser.Parser.ParseTitle("Series.Title.23.01.15");
            var localEpisode = new LocalEpisode
            {
                FileEpisodeInfo = fileEpisodeInfo,
                FolderEpisodeInfo = folderEpisodeInfo,
                Path = @"C:\Test\Unsorted TV\Series.Title.23.01.15\Series.Title.23.01.15.720p.HDTV-Whisparr.mkv".AsOsAgnostic(),
                Series = _series
            };

            Subject.Aggregate(localEpisode, null);

            Mocker.GetMock<IParsingService>()
                  .Verify(v => v.GetEpisodes(fileEpisodeInfo, _series, localEpisode.SceneSource, null), Times.Once());
        }

        [Test]
        public void should_use_folder_when_only_one_video_file()
        {
            var fileEpisodeInfo = Parser.Parser.ParseTitle("Series.Title.23.01.15");
            var folderEpisodeInfo = Parser.Parser.ParseTitle("Series.Title.23.01.15");
            var localEpisode = new LocalEpisode
            {
                FileEpisodeInfo = fileEpisodeInfo,
                FolderEpisodeInfo = folderEpisodeInfo,
                Path = @"C:\Test\Unsorted TV\Series.Title.23.01.15\Series.Title.23.01.15.mkv".AsOsAgnostic(),
                Series = _series
            };

            Subject.Aggregate(localEpisode, null);

            Mocker.GetMock<IParsingService>()
                  .Verify(v => v.GetEpisodes(folderEpisodeInfo, _series, localEpisode.SceneSource, null), Times.Once());
        }

        [Test]
        public void should_use_file_when_folder_is_absolute_and_file_is_not()
        {
            var fileEpisodeInfo = Parser.Parser.ParseTitle("Series.Title.23.01.15");
            var folderEpisodeInfo = Parser.Parser.ParseTitle("Series.Title.01");
            var localEpisode = new LocalEpisode
                               {
                                   FileEpisodeInfo = fileEpisodeInfo,
                                   FolderEpisodeInfo = folderEpisodeInfo,
                                   Path = @"C:\Test\Unsorted TV\Series.Title.101\Series.Title.23.01.15.mkv".AsOsAgnostic(),
                                   Series = _series
                               };

            Subject.Aggregate(localEpisode, null);

            Mocker.GetMock<IParsingService>()
                  .Verify(v => v.GetEpisodes(fileEpisodeInfo, _series, localEpisode.SceneSource, null), Times.Once());
        }

        [Test]
        [Ignore("No specials in scene releases")]
        public void should_use_special_info_when_not_null()
        {
            var fileEpisodeInfo = Parser.Parser.ParseTitle("S00E01");
            var specialEpisodeInfo = fileEpisodeInfo.JsonClone();

            var localEpisode = new LocalEpisode
                               {
                                   FileEpisodeInfo = fileEpisodeInfo,
                                   Path = @"C:\Test\TV\Series\Specials\S00E01.mkv".AsOsAgnostic(),
                                   Series = _series
                               };

            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetEpisodes(fileEpisodeInfo, _series, It.IsAny<bool>(), null))
                  .Returns(new List<Episode>());

            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.ParseSpecialEpisodeTitle(fileEpisodeInfo, It.IsAny<string>(), _series))
                  .Returns(specialEpisodeInfo);

            Subject.Aggregate(localEpisode, null);

            Mocker.GetMock<IParsingService>()
                  .Verify(v => v.GetEpisodes(specialEpisodeInfo, _series, localEpisode.SceneSource, null), Times.Once());
        }

        private LocalEpisode GivenDatedFileWithoutDirectMatch(string fileName, List<Episode> siteEpisodes)
        {
            var fileEpisodeInfo = Parser.Parser.ParseTitle(fileName);

            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetEpisodes(It.IsAny<ParsedEpisodeInfo>(), _series, It.IsAny<bool>(), null))
                  .Returns(new List<Episode>());

            Mocker.GetMock<IEpisodeService>()
                  .Setup(s => s.GetEpisodeBySeries(_series.Id))
                  .Returns(siteEpisodes);

            return new LocalEpisode
            {
                FileEpisodeInfo = fileEpisodeInfo,
                Path = $@"C:\Test\Unsorted\{fileName}.mp4".AsOsAgnostic(),
                Series = _series
            };
        }

        [Test]
        public void should_pick_scene_by_performers_when_several_scenes_share_the_date()
        {
            var localEpisode = GivenDatedFileWithoutDirectMatch("teenytaboo.24.04.22.maria.kazi", new List<Episode>
            {
                new Episode { Id = 20, AirDate = "2024-04-22", Title = "Kitchen Fun Takes A Turn", Actors = new List<Actor> { new Actor { Name = "Maria Kazi" } } },
                new Episode { Id = 21, AirDate = "2024-04-22", Title = "Garden Fun Takes A Turn", Actors = new List<Actor> { new Actor { Name = "Rose Carter" } } }
            });

            Subject.Aggregate(localEpisode, null);

            localEpisode.Episodes.Should().ContainSingle().Which.Id.Should().Be(20);
        }

        [Test]
        public void should_offer_same_day_scenes_as_candidates_when_nothing_decides()
        {
            var localEpisode = GivenDatedFileWithoutDirectMatch("teenytaboo.24.04.22.unknown.girl", new List<Episode>
            {
                new Episode { Id = 20, AirDate = "2024-04-22", Title = "Kitchen Fun Takes A Turn", Actors = new List<Actor> { new Actor { Name = "Maria Kazi" } } },
                new Episode { Id = 21, AirDate = "2024-04-22", Title = "Garden Fun Takes A Turn", Actors = new List<Actor> { new Actor { Name = "Rose Carter" } } },
                new Episode { Id = 22, AirDate = "2024-05-01", Title = "Another Day Entirely", Actors = new List<Actor>() }
            });

            Subject.Aggregate(localEpisode, null);

            localEpisode.Episodes.Should().BeEmpty();
            localEpisode.CandidateEpisodes.Select(e => e.Id).Should().BeEquivalentTo(new[] { 20, 21 });
        }

        [Test]
        public void should_offer_scenes_of_performer_and_not_count_performer_in_site_name()
        {
            _series.Title = "Tad Pole Studio";
            var localEpisode = GivenDatedFileWithoutDirectMatch("TadPoleStudio - Haley Reed", new List<Episode>
            {
                new Episode { Id = 20, Title = "Flatmate Moves In Today", Actors = new List<Actor> { new Actor { Name = "Haley Reed" } } },
                new Episode { Id = 21, Title = "Blonde Visits The House", Actors = new List<Actor> { new Actor { Name = "Haley Reed" } } },
                new Episode { Id = 22, Title = "Another Day Entirely", Actors = new List<Actor> { new Actor { Name = "Tad Pole" } } }
            });

            Subject.Aggregate(localEpisode, null);

            localEpisode.Episodes.Should().BeEmpty();
            localEpisode.CandidateEpisodes.Select(e => e.Id).Should().BeEquivalentTo(new[] { 20, 21 });
        }
    }
}

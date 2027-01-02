using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Performers;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Performers
{
    [TestFixture]
    public class PerformerSiteCleanupServiceFixture : CoreTest<PerformerSiteCleanupService>
    {
        private Series _site;
        private Series _jane;
        private List<Episode> _siteScenes;
        private List<Episode> _janeScenes;
        private EpisodeFile _file;

        [SetUp]
        public void Setup()
        {
            _site = new Series { Id = 1, TvdbId = 7, Title = "Blue Site", Path = @"C:\media\Blue Site".AsOsAgnostic(), MonitorNewItems = NewItemMonitorTypes.None };
            _jane = new Series { Id = 2, TvdbId = -1, Title = "Jane Doe", PerformerId = "jane-id", Monitored = true, Path = @"C:\media\Jane Doe".AsOsAgnostic() };
            _siteScenes = new List<Episode>
            {
                new Episode { Id = 10, SeriesId = 1, TvdbId = 100, EpisodeFileId = 5, Monitored = true },
                new Episode { Id = 11, SeriesId = 1, TvdbId = 101 }
            };
            _janeScenes = new List<Episode> { new Episode { Id = 20, SeriesId = 2, TvdbId = 100, SiteId = 7 } };
            _file = new EpisodeFile { Id = 5, SeriesId = 1, RelativePath = "scene.mp4", Size = 50 };

            Mocker.GetMock<ISeriesService>().Setup(s => s.GetAllSeries()).Returns(() => new List<Series> { _site, _jane });
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodesBySeries(It.IsAny<List<int>>())).Returns(() => _janeScenes);
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(1)).Returns(() => _siteScenes);
            Mocker.GetMock<IMediaFileService>().Setup(s => s.GetFilesBySeries(1)).Returns(() => new List<EpisodeFile> { _file });
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetFiles(It.IsAny<string>(), It.IsAny<bool>())).Returns(System.Array.Empty<string>());
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(It.IsAny<string>())).Returns(true);
        }

        private void Cleanup()
        {
            Subject.Execute(new PerformerSiteCleanupCommand { SeriesIds = new List<int> { 1 } });
        }

        private void VerifyKept()
        {
            Mocker.GetMock<ISeriesService>().Verify(s => s.DeleteSeries(It.IsAny<List<int>>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_offer_site_that_is_only_there_for_a_performer()
        {
            var item = Subject.GetCandidates().Single();

            item.SeriesId.Should().Be(1);
            item.FileCount.Should().Be(1);
            item.Size.Should().Be(50);
            item.Performers.Should().Equal("Jane Doe");
        }

        [Test]
        public void should_not_offer_site_that_monitors_new_scenes()
        {
            _site.MonitorNewItems = NewItemMonitorTypes.All;
            Subject.GetCandidates().Should().BeEmpty();
        }

        [Test]
        public void should_not_offer_site_with_another_wanted_scene()
        {
            _siteScenes[1].Monitored = true;
            Subject.GetCandidates().Should().BeEmpty();
        }

        [Test]
        public void should_not_offer_site_with_a_file_of_another_scene()
        {
            _siteScenes[1].EpisodeFileId = 6;
            Subject.GetCandidates().Should().BeEmpty();
        }

        [Test]
        public void should_not_offer_site_with_a_movie()
        {
            _siteScenes.Add(new Episode { Id = 12, SeriesId = 1, TvdbId = 100, ItemType = EpisodeItemType.Movie });
            Subject.GetCandidates().Should().BeEmpty();
        }

        [Test]
        public void should_not_offer_site_when_the_performer_has_another_file_of_the_scene()
        {
            _janeScenes[0].EpisodeFileId = 9;
            Subject.GetCandidates().Should().BeEmpty();
        }

        [Test]
        public void should_not_offer_site_with_a_file_without_a_scene()
        {
            _siteScenes[0].EpisodeFileId = 0;
            Subject.GetCandidates().Should().BeEmpty();
        }

        [Test]
        public void should_move_files_and_remove_site_without_deleting_files()
        {
            var subtitle = Path.Combine(_site.Path, "scene.en.srt");
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetFiles(_site.Path, false)).Returns(new[] { subtitle });
            Mocker.GetMock<IMoveEpisodeFiles>()
                  .Setup(s => s.MoveEpisodeFile(_file, _jane, It.IsAny<List<Episode>>()))
                  .Callback<EpisodeFile, Series, List<Episode>>((f, s, e) => f.RelativePath = "new.mp4")
                  .Returns(_file);

            Cleanup();

            _file.SeriesId.Should().Be(2);
            _janeScenes[0].EpisodeFileId.Should().Be(5);
            _janeScenes[0].Monitored.Should().BeTrue();
            _siteScenes[0].EpisodeFileId.Should().Be(0);

            Mocker.GetMock<IMediaFileService>().Verify(s => s.Update(_file), Times.Once());
            Mocker.GetMock<IDiskTransferService>().Verify(s => s.TransferFile(subtitle, Path.Combine(_jane.Path, "new.en.srt"), TransferMode.Move, false), Times.Once());
            Mocker.GetMock<ISeriesService>().Verify(s => s.DeleteSeries(It.Is<List<int>>(l => l.Single() == 1), false, false), Times.Once());
            Mocker.GetMock<IDiskProvider>().Verify(s => s.DeleteFolder(_site.Path, true), Times.Once());
            Mocker.GetMock<IManageCommandQueue>().Verify(s => s.Push(It.Is<RescanSeriesCommand>(c => c.SeriesId == 2), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()), Times.Once());
        }

        [Test]
        public void should_keep_site_when_a_file_cannot_be_moved()
        {
            Mocker.GetMock<IMoveEpisodeFiles>()
                  .Setup(s => s.MoveEpisodeFile(_file, _jane, It.IsAny<List<Episode>>()))
                  .Callback<EpisodeFile, Series, List<Episode>>((f, s, e) => f.RelativePath = "new.mp4")
                  .Throws(new IOException("locked"));

            Cleanup();

            VerifyKept();
            _file.SeriesId.Should().Be(1);
            _file.RelativePath.Should().Be("scene.mp4");
            _siteScenes[0].EpisodeFileId.Should().Be(5);
            ExceptionVerification.ExpectedErrors(1);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_keep_folder_with_other_files()
        {
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetFiles(_site.Path, true)).Returns(new[] { Path.Combine(_site.Path, "notes.txt") });

            Cleanup();

            Mocker.GetMock<IDiskProvider>().Verify(s => s.DeleteFolder(It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_only_touch_chosen_sites()
        {
            Subject.Execute(new PerformerSiteCleanupCommand { SeriesIds = new List<int> { 99 } });
            VerifyKept();
        }
    }
}

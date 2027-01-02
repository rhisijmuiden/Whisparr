using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.ImportLists;
using NzbDrone.Core.ImportLists.TPDb;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Performers;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Performers
{
    [TestFixture]
    public class PerformerFolderServiceFixture : CoreTest<PerformerFolderService>
    {
        private readonly string _root = @"C:\media".AsOsAgnostic();
        private ImportListDefinition _follow;

        [SetUp]
        public void Setup()
        {
            _follow = new ImportListDefinition
            {
                Name = "Follow: Jane Doe",
                RootFolderPath = _root,
                QualityProfileId = 4,
                SearchForMissingEpisodes = true,
                Settings = new TPDbPerformerSettings { PerformerId = "JANE-ID", PerformerName = "Jane Doe" }
            };

            Mocker.GetMock<IConfigService>().SetupGet(s => s.TpdbApiKey).Returns("key");
            Mocker.GetMock<ISeriesService>().Setup(s => s.AllSeriesTvdbIds()).Returns(new List<int> { 7, -3 });
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetAllSeriesPaths()).Returns(new Dictionary<int, string>());
            Mocker.GetMock<IBuildFileNames>().Setup(s => s.GetSeriesFolder(It.IsAny<Series>(), null)).Returns("Jane Doe");
            Mocker.GetMock<IAddSeriesService>().Setup(s => s.AddSeries(It.IsAny<Series>())).Returns<Series>(s => s);
        }

        [Test]
        public void should_make_folder_with_name_of_performer()
        {
            var folder = Subject.EnsureFolder(_follow);

            folder.Path.Should().Be(Path.Combine(_root, "Jane Doe"));
            folder.PerformerId.Should().Be("jane-id");
            folder.TvdbId.Should().Be(-4);
            folder.Monitored.Should().BeTrue();
            folder.MonitorNewItems.Should().Be(NewItemMonitorTypes.All);
            folder.AddOptions.SearchForMissingEpisodes.Should().BeTrue();
        }

        [TestCase(true, 1)]
        [TestCase(false, 0)]
        public void should_create_folder_on_disk_when_root_folder_is_there(bool rootExists, int times)
        {
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(_root)).Returns(rootExists);

            Subject.EnsureFolder(_follow);

            Mocker.GetMock<IDiskProvider>().Verify(s => s.CreateFolder(Path.Combine(_root, "Jane Doe")), Times.Exactly(times));
        }

        [Test]
        public void should_not_share_the_folder_of_a_site_with_the_same_name()
        {
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetAllSeriesPaths()).Returns(new Dictionary<int, string> { { 1, Path.Combine(_root, "Jane Doe") } });

            Subject.EnsureFolder(_follow).Path.Should().Be(Path.Combine(_root, "Jane Doe (Performer)"));
        }

        [Test]
        public void should_not_make_a_second_folder()
        {
            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByPerformerId("jane-id")).Returns(new Series { Id = 1, PerformerId = "jane-id" });

            Subject.EnsureFolder(_follow).Id.Should().Be(1);
            Mocker.GetMock<IAddSeriesService>().Verify(s => s.AddSeries(It.IsAny<Series>()), Times.Never());
        }

        [Test]
        public void should_not_make_folder_without_key()
        {
            Mocker.GetMock<IConfigService>().SetupGet(s => s.TpdbApiKey).Returns("");

            Subject.EnsureFolder(_follow).Should().BeNull();
            ExceptionVerification.ExpectedWarns(1);
        }

        [TestCase(5)]
        [TestCase(0)]
        public void should_only_keep_folder_with_files_after_unfollowing(int fileId)
        {
            var folder = new Series { Id = 1, PerformerId = "jane-id", Monitored = true };
            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByPerformerId("jane-id")).Returns(folder);
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(1)).Returns(new List<Episode> { new Episode { EpisodeFileId = fileId } });

            Subject.Release("JANE-ID");

            Mocker.GetMock<ISeriesService>().Verify(s => s.DeleteSeries(It.IsAny<List<int>>(), false, false), Times.Exactly(fileId == 0 ? 1 : 0));
            folder.Monitored.Should().Be(fileId == 0);
        }
    }
}

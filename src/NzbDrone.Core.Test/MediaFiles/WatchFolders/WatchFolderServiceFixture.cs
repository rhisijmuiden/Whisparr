using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.MediaFiles.WatchFolders;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.WatchFolders
{
    [TestFixture]
    public class WatchFolderServiceFixture : CoreTest<WatchFolderService>
    {
        private string _library;
        private string _dump;
        private string _sitePath;

        [SetUp]
        public void Setup()
        {
            _library = @"C:\Downloads\Whisparr".AsOsAgnostic();
            _dump = @"C:\Downloads\xxx".AsOsAgnostic();
            _sitePath = @"C:\Downloads\xxx\Czech - Garden Party".AsOsAgnostic();

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetPathRoot(It.IsAny<string>()))
                  .Returns(@"C:\".AsOsAgnostic());

            Mocker.GetMock<IRootFolderService>()
                  .Setup(s => s.All())
                  .Returns(new List<RootFolder> { new RootFolder { Path = _library } });

            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.GetAllSeriesPaths())
                  .Returns(new Dictionary<int, string> { { 3, _sitePath } });

            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.GetSeries(3))
                  .Returns(new Series { Id = 3, Title = "Czech Garden Party", Path = _sitePath });

            Mocker.GetMock<IAppFolderInfo>()
                  .SetupGet(s => s.AppDataFolder)
                  .Returns(@"C:\ProgramData\Whisparr".AsOsAgnostic());

            Mocker.GetMock<IWatchFolderRepository>()
                  .Setup(s => s.All())
                  .Returns(new List<WatchFolder>());
        }

        [Test]
        public void should_name_the_site_whose_folder_is_inside_the_watch_folder()
        {
            var conflict = Subject.FindPathConflict(_dump);

            conflict.Should().NotBeNull();
            conflict.Reason.Should().Be("WatchFolderOverlapsRootFolder");
            conflict.SiteTitle.Should().Be("Czech Garden Party");
            conflict.ConflictPath.Should().Be(_sitePath);
        }

        [Test]
        public void should_name_the_root_folder_that_overlaps()
        {
            var conflict = Subject.FindPathConflict(_library);

            conflict.Reason.Should().Be("WatchFolderOverlapsRootFolder");
            conflict.ConflictPath.Should().Be(_library);
            conflict.SiteTitle.Should().BeNull();
        }

        [Test]
        public void should_allow_a_folder_next_to_the_library()
        {
            Subject.FindPathConflict(@"C:\Downloads\Complete".AsOsAgnostic()).Should().BeNull();
            Subject.GetPathConflict(@"C:\Downloads\Complete".AsOsAgnostic()).Should().BeNull();
        }
    }
}

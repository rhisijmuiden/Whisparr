using System.Collections.Generic;
using System.IO;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Commands;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.TvTests
{
    [TestFixture]
    public class SiteFolderMoveServiceFixture : CoreTest<SiteFolderMoveService>
    {
        private Series _series;
        private string _root;
        private string _otherRoot;

        [SetUp]
        public void Setup()
        {
            _root = @"C:\Media\Whisparr".AsOsAgnostic();
            _otherRoot = @"C:\Media\xxx".AsOsAgnostic();

            _series = Builder<Series>.CreateNew()
                                     .With(s => s.Id = 1)
                                     .With(s => s.Title = "Czech Garden Party")
                                     .With(s => s.SortTitle = "czech garden party")
                                     .With(s => s.Path = Path.Combine(_otherRoot, "Czech Garden Party"))
                                     .Build();

            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(1)).Returns(_series);
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetAllSeries()).Returns(new List<Series> { _series });
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetAllSeriesPaths()).Returns(new Dictionary<int, string> { { 1, _series.Path } });

            Mocker.GetMock<IRootFolderService>().Setup(s => s.All())
                  .Returns(new List<RootFolder> { new RootFolder { Path = _root } });

            Mocker.GetMock<IBuildFileNames>().Setup(s => s.GetSeriesFolder(It.IsAny<Series>(), null))
                  .Returns("Czech Garden Party");

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(_series.Path)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(_root)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetFiles(_series.Path, true))
                  .Returns(new[] { Path.Combine(_series.Path, "a.mp4") });
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetFileSize(It.IsAny<string>())).Returns(1000);

            Mocker.GetMock<IManageCommandQueue>().Setup(s => s.All()).Returns(new List<CommandModel>());
            Mocker.GetMock<IManageCommandQueue>()
                  .Setup(s => s.Push(It.IsAny<MoveSeriesCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()))
                  .Returns(new CommandModel { Id = 42 });
        }

        [Test]
        public void should_report_site_outside_root_folder()
        {
            Subject.GetSitesOutsideRootFolders().Should().ContainSingle();

            var preview = Subject.Preview(1, _root, null);

            preview.IsInRootFolder.Should().BeFalse();
            preview.SuggestedFolderName.Should().Be("Czech Garden Party");
            preview.DestinationPath.Should().Be(Path.Combine(_root, "Czech Garden Party"));
            preview.SourceSize.Should().Be(1000);
            preview.CanMove.Should().BeTrue();
        }

        [Test]
        public void should_refuse_unknown_root_folder()
        {
            Subject.Preview(1, @"C:\Elsewhere".AsOsAgnostic(), null).Problems
                   .Should().Contain(SiteFolderMoveProblem.RootFolderNotFound);
        }

        [TestCase("..")]
        [TestCase("a/b")]
        [TestCase("a\\b")]
        public void should_refuse_invalid_folder_name(string name)
        {
            Subject.Preview(1, _root, name).Problems.Should().Contain(SiteFolderMoveProblem.InvalidFolderName);
        }

        [Test]
        public void should_refuse_destination_with_files()
        {
            var destination = Path.Combine(_root, "Czech Garden Party");
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(destination)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetFiles(destination, true)).Returns(new[] { Path.Combine(destination, "x.mp4") });

            Subject.Preview(1, _root, null).Problems.Should().Contain(SiteFolderMoveProblem.DestinationNotEmpty);
        }

        [Test]
        public void should_refuse_when_not_enough_space_on_other_volume()
        {
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetAvailableSpace(_root)).Returns(10);

            Subject.Preview(1, _root, null).Problems.Should().Contain(SiteFolderMoveProblem.NotEnoughSpace);
        }

        [Test]
        public void should_update_path_and_queue_move()
        {
            var result = Subject.Move(1, _root, null);

            result.CommandId.Should().Be(42);

            Mocker.GetMock<ISeriesService>()
                  .Verify(v => v.UpdateSeries(It.Is<Series>(s => s.Path == Path.Combine(_root, "Czech Garden Party")), It.IsAny<bool>(), It.IsAny<bool>()), Times.Once());

            Mocker.GetMock<IManageCommandQueue>()
                  .Verify(v => v.Push(It.Is<MoveSeriesCommand>(c => c.SourcePath == Path.Combine(_otherRoot, "Czech Garden Party")), It.IsAny<CommandPriority>(), CommandTrigger.Manual), Times.Once());
        }

        [Test]
        public void should_not_touch_anything_when_move_is_refused()
        {
            var result = Subject.Move(1, @"C:\Elsewhere".AsOsAgnostic(), null);

            result.CommandId.Should().BeNull();
            Mocker.GetMock<ISeriesService>().Verify(v => v.UpdateSeries(It.IsAny<Series>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void bulk_preview_should_flag_two_sites_moving_into_the_same_folder()
        {
            var other = Builder<Series>.CreateNew()
                                       .With(s => s.Id = 2)
                                       .With(s => s.Path = Path.Combine(_otherRoot, "Czech Garden Party 2"))
                                       .Build();

            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(2)).Returns(other);

            var previews = Subject.PreviewBulk(new List<int> { 1, 2 }, _root);

            previews.Should().HaveCount(2);
            previews.Should().OnlyContain(p => p.Problems.Contains(SiteFolderMoveProblem.DestinationUsedByOtherSite));
            previews.Should().OnlyContain(p => p.SourceSize == 0);
        }
    }
}

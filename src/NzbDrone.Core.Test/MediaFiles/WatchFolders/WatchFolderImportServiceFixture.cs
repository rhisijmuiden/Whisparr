using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Download;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.MediaFiles.WatchFolders;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.WatchFolders
{
    [TestFixture]
    public class WatchFolderImportServiceFixture : CoreTest<WatchFolderImportService>
    {
        private string _root;
        private WatchFolder _watchFolder;
        private List<WatchFolderItem> _items;
        private Series _series;

        [SetUp]
        public void Setup()
        {
            _root = Path.Combine(TempFolder, "watch");
            Directory.CreateDirectory(_root);

            _watchFolder = new WatchFolder { Id = 1, Path = _root, Enabled = true, ImportMode = WatchFolderImportMode.Move, CleanUpFolders = true };
            _items = new List<WatchFolderItem>();
            _series = new Series { Id = 5, Title = "Site" };

            Mocker.GetMock<IWatchFolderService>().Setup(s => s.All()).Returns(() => new List<WatchFolder> { _watchFolder });
            Mocker.GetMock<IWatchFolderService>().Setup(s => s.CheckAccess(It.IsAny<WatchFolder>())).Returns(new WatchFolderHealth { Exists = true, Readable = true, Writable = true });

            Mocker.GetMock<IWatchFolderItemRepository>().Setup(s => s.GetByWatchFolder(1)).Returns(() => _items.ToList());
            Mocker.GetMock<IWatchFolderItemRepository>().Setup(s => s.Insert(It.IsAny<WatchFolderItem>()))
                  .Returns<WatchFolderItem>(i =>
                  {
                      i.Id = _items.Count + 1;
                      _items.Add(i);
                      return i;
                  });

            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.FilterPaths(It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), It.IsAny<bool>()))
                  .Returns<string, IEnumerable<string>, bool>((b, f, x) => f.ToList());
        }

        private string GivenFile(string relative, bool old = true)
        {
            var path = Path.Combine(_root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, new byte[100]);

            if (old)
            {
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));
            }

            return path;
        }

        private void GivenMatch()
        {
            Mocker.GetMock<IWatchFolderSeriesResolver>()
                  .Setup(s => s.Resolve(It.IsAny<string>(), It.IsAny<string>()))
                  .Returns(new WatchFolderMatch { Series = _series, MatchedBy = "FileName" });
        }

        private void GivenImportResult(bool imported)
        {
            var decision = imported
                ? new ImportDecision(new LocalEpisode { Episodes = new List<Episode> { new Episode { Title = "Scene" } } })
                : new ImportDecision(new LocalEpisode(), new ImportRejection(ImportRejectionReason.NotQualityUpgrade, "Not an upgrade"));

            var result = imported ? new ImportResult(decision, new EpisodeFile()) : new ImportResult(decision, "Rejected");

            Mocker.GetMock<IDownloadedEpisodesImportService>()
                  .Setup(s => s.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                  .Returns(new List<ImportResult> { result });
        }

        [Test]
        public void should_record_no_match_with_what_was_tried()
        {
            GivenFile("Collection/unknown.mp4");
            Mocker.GetMock<IWatchFolderSeriesResolver>()
                  .Setup(s => s.Resolve(It.IsAny<string>(), It.IsAny<string>()))
                  .Returns(new WatchFolderMatch { Tried = new List<string> { "FileName", "Folder:Collection" } });

            Subject.Execute(new WatchFolderScanCommand());

            _items.Should().ContainSingle();
            _items[0].Status.Should().Be(WatchFolderItemStatus.NoMatch);
            _items[0].Message.Should().Contain("Folder:Collection");
            Mocker.GetMock<IDownloadedEpisodesImportService>().Verify(s => s.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()), Times.Never());
        }

        [Test]
        public void should_add_unknown_site_and_wait_for_its_scenes()
        {
            _watchFolder.AutoAddSites = true;
            GivenFile("NewSite/scene.mp4");
            Mocker.GetMock<IWatchFolderSeriesResolver>()
                  .Setup(s => s.Resolve(It.IsAny<string>(), It.IsAny<string>()))
                  .Returns(new WatchFolderMatch());
            Mocker.GetMock<IWatchFolderSiteAdder>()
                  .Setup(s => s.TryAddSite(_watchFolder, It.IsAny<string>()))
                  .Returns(new WatchFolderSiteAddResult { Series = new Series { Id = 9, Title = "New Site" }, FoundBy = "NewSite" });

            Subject.Execute(new WatchFolderScanCommand());

            _items.Should().ContainSingle();
            _items[0].Status.Should().Be(WatchFolderItemStatus.Waiting);
            _items[0].Reason.Should().Be("WatchFolderReasonSiteAdded");
            _items[0].SeriesId.Should().Be(9);
            _items[0].MatchedBy.Should().Be("AutoAdded:NewSite");
            Mocker.GetMock<IDownloadedEpisodesImportService>().Verify(s => s.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()), Times.Never());
        }

        [Test]
        public void should_not_add_sites_when_auto_add_is_off()
        {
            _watchFolder.AutoAddSites = false;
            GivenFile("NewSite/scene.mp4");
            Mocker.GetMock<IWatchFolderSeriesResolver>()
                  .Setup(s => s.Resolve(It.IsAny<string>(), It.IsAny<string>()))
                  .Returns(new WatchFolderMatch());

            Subject.Execute(new WatchFolderScanCommand());

            _items[0].Status.Should().Be(WatchFolderItemStatus.NoMatch);
            Mocker.GetMock<IWatchFolderSiteAdder>().Verify(s => s.TryAddSite(It.IsAny<WatchFolder>(), It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_wait_while_a_new_site_is_still_being_refreshed()
        {
            _series.Added = DateTime.UtcNow.AddMinutes(-2);
            _series.LastInfoSync = null;
            GivenFile("Site/scene.mp4");
            GivenMatch();

            Subject.Execute(new WatchFolderScanCommand());

            _items[0].Status.Should().Be(WatchFolderItemStatus.Waiting);
            _items[0].Reason.Should().Be("WatchFolderReasonSiteAdded");
            Mocker.GetMock<IDownloadedEpisodesImportService>().Verify(s => s.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()), Times.Never());
        }

        [Test]
        public void should_wait_for_files_that_are_still_being_written()
        {
            GivenFile("new.mp4", old: false);
            GivenMatch();

            Subject.Execute(new WatchFolderScanCommand());

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Waiting);
            Mocker.GetMock<IWatchFolderSeriesResolver>().Verify(s => s.Resolve(It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_ignore_non_video_files()
        {
            GivenFile("readme.nfo");
            GivenFile("cover.jpg");

            Subject.Execute(new WatchFolderScanCommand());

            _items.Should().BeEmpty();
        }

        [Test]
        public void should_import_with_copy_mode_and_not_import_twice()
        {
            _watchFolder.ImportMode = WatchFolderImportMode.Copy;
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenImportResult(true);

            Subject.Execute(new WatchFolderScanCommand());
            Subject.Execute(new WatchFolderScanCommand { Force = true });

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Imported);
            _items.Single().Message.Should().Be("Site - Scene");
            Mocker.GetMock<IDownloadedEpisodesImportService>().Verify(s => s.ProcessPath(It.IsAny<string>(), ImportMode.Copy, _series, null), Times.Once());
        }

        [Test]
        public void should_not_retry_rejected_files_until_retry_interval_unless_forced()
        {
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenImportResult(false);

            Subject.Execute(new WatchFolderScanCommand());
            Subject.Execute(new WatchFolderScanCommand());

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Rejected);
            _items.Single().Message.Should().Contain("Not an upgrade");
            Mocker.GetMock<IDownloadedEpisodesImportService>().Verify(s => s.ProcessPath(It.IsAny<string>(), ImportMode.Move, _series, null), Times.Once());

            Subject.Execute(new WatchFolderScanCommand { Force = true });

            Mocker.GetMock<IDownloadedEpisodesImportService>().Verify(s => s.ProcessPath(It.IsAny<string>(), ImportMode.Move, _series, null), Times.Exactly(2));
        }

        [Test]
        public void should_remove_folder_with_only_leftovers_after_move()
        {
            var file = GivenFile("Site 2015/scene.mp4");
            GivenFile("Site 2015/scene.nfo");
            GivenMatch();
            GivenImportResult(true);

            Mocker.GetMock<IDownloadedEpisodesImportService>()
                  .Setup(s => s.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                  .Callback(() => File.Delete(file))
                  .Returns(new List<ImportResult> { new ImportResult(new ImportDecision(new LocalEpisode()), new EpisodeFile()) });

            Mocker.GetMock<NzbDrone.Common.Disk.IDiskProvider>()
                  .Setup(s => s.DeleteFolder(It.IsAny<string>(), true))
                  .Callback<string, bool>((p, r) => Directory.Delete(p, r));

            Subject.Execute(new WatchFolderScanCommand());

            Directory.Exists(Path.Combine(_root, "Site 2015")).Should().BeFalse();
            Directory.Exists(_root).Should().BeTrue();
        }

        [Test]
        public void should_keep_folder_with_other_content_after_move()
        {
            var file = GivenFile("Site 2015/scene.mp4");
            GivenFile("Site 2015/photos.zip");

            GivenMatch();
            Mocker.GetMock<IDownloadedEpisodesImportService>()
                  .Setup(s => s.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                  .Callback(() => File.Delete(file))
                  .Returns(new List<ImportResult> { new ImportResult(new ImportDecision(new LocalEpisode()), new EpisodeFile()) });

            Subject.Execute(new WatchFolderScanCommand());

            Mocker.GetMock<NzbDrone.Common.Disk.IDiskProvider>().Verify(s => s.DeleteFolder(It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_skip_watch_folder_that_overlaps_library()
        {
            GivenFile("scene.mp4");
            Mocker.GetMock<IWatchFolderService>().Setup(s => s.GetPathConflict(_root, 1)).Returns("WatchFolderOverlapsRootFolder");

            Subject.Execute(new WatchFolderScanCommand());

            _items.Should().BeEmpty();
            _watchFolder.LastScanError.Should().Be("WatchFolderOverlapsRootFolder");
            ExceptionVerification.ExpectedWarns(1);
        }
    }
}

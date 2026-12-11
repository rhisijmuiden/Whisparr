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
using NzbDrone.Core.Qualities;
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

        private void GivenMatch(string matchedBy = "FileName")
        {
            Mocker.GetMock<IWatchFolderSeriesResolver>()
                  .Setup(s => s.Resolve(It.IsAny<WatchFolder>(), It.IsAny<string>()))
                  .Returns(() => new WatchFolderMatch { Series = _series, MatchedBy = matchedBy });
        }

        private void GivenNoMatch(params string[] tried)
        {
            Mocker.GetMock<IWatchFolderSeriesResolver>()
                  .Setup(s => s.Resolve(It.IsAny<WatchFolder>(), It.IsAny<string>()))
                  .Returns(() => new WatchFolderMatch { Tried = tried.ToList() });
        }

        private LocalEpisode GivenDecision(bool approved, string sceneMatchedBy = "Parsed", Action onImport = null, params ImportRejection[] rejections)
        {
            var localEpisode = new LocalEpisode
            {
                Episodes = new List<Episode> { new Episode { Id = 11, Title = "Scene" } },
                EpisodeMatchedBy = sceneMatchedBy,
                Size = 100
            };

            var decision = approved ? new ImportDecision(localEpisode) : new ImportDecision(localEpisode, rejections.Any() ? rejections : new[] { new ImportRejection(ImportRejectionReason.Unknown, "Something else") });

            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), It.IsAny<Series>(), null, null, true))
                  .Returns(() => new List<ImportDecision> { decision });

            Mocker.GetMock<IImportApprovedEpisodes>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), true, null, It.IsAny<ImportMode>()))
                  .Callback(() => onImport?.Invoke())
                  .Returns<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, n, c, m) => d.Select(x => new ImportResult(x, new EpisodeFile())).ToList());

            return localEpisode;
        }

        private void Scan(bool force = false)
        {
            // The first look only notes the size, the second one imports when the size did not change
            Subject.Execute(new WatchFolderScanCommand { Force = force });
            Subject.Execute(new WatchFolderScanCommand { Force = force });
        }

        private void VerifyImported(Times times)
        {
            Mocker.GetMock<IImportApprovedEpisodes>().Verify(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()), times);
        }

        [Test]
        public void should_check_size_before_doing_anything_with_a_new_file()
        {
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenDecision(true);

            Subject.Execute(new WatchFolderScanCommand());

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Waiting);
            _items.Single().Reason.Should().Be("WatchFolderReasonCheckingSize");
            VerifyImported(Times.Never());
        }

        [Test]
        public void should_record_no_match_with_what_was_tried()
        {
            GivenFile("Collection/unknown.mp4");
            GivenNoMatch("FileName", "Folder:Collection");

            Scan();

            _items.Should().ContainSingle();
            _items[0].Status.Should().Be(WatchFolderItemStatus.NoMatch);
            _items[0].Message.Should().Contain("Folder:Collection");
            VerifyImported(Times.Never());
        }

        [Test]
        public void should_add_unknown_site_and_wait_for_its_scenes()
        {
            _watchFolder.AutoAddSites = true;
            GivenFile("NewSite/scene.mp4");
            GivenNoMatch();
            Mocker.GetMock<IWatchFolderSiteAdder>()
                  .Setup(s => s.TryAddSite(_watchFolder, It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), false))
                  .Returns(new WatchFolderSiteAddResult { Series = new Series { Id = 9, Title = "New Site" }, FoundBy = "NewSite", IsNew = true });

            Scan();

            _items.Should().ContainSingle();
            _items[0].Status.Should().Be(WatchFolderItemStatus.Waiting);
            _items[0].Reason.Should().Be("WatchFolderReasonSiteAdded");
            _items[0].SeriesId.Should().Be(9);
            _items[0].MatchedBy.Should().Be("AutoAdded:NewSite");
            VerifyImported(Times.Never());
        }

        [Test]
        public void should_not_add_sites_when_auto_add_is_off()
        {
            _watchFolder.AutoAddSites = false;
            GivenFile("NewSite/scene.mp4");
            GivenNoMatch();

            Scan();

            _items[0].Status.Should().Be(WatchFolderItemStatus.NoMatch);
            Mocker.GetMock<IWatchFolderSiteAdder>().Verify(s => s.TryAddSite(It.IsAny<WatchFolder>(), It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_only_preview_adding_a_site_in_dry_run()
        {
            _watchFolder.AutoAddSites = true;
            _watchFolder.DryRun = true;
            GivenFile("NewSite/scene.mp4");
            GivenNoMatch();
            Mocker.GetMock<IWatchFolderSiteAdder>()
                  .Setup(s => s.TryAddSite(_watchFolder, It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), true))
                  .Returns(new WatchFolderSiteAddResult { Series = new Series { Id = 0, Title = "New Site" }, FoundBy = "NewSite", IsNew = true });

            Scan();

            _items[0].Status.Should().Be(WatchFolderItemStatus.Preview);
            _items[0].Reason.Should().Be("WatchFolderReasonWouldAddSite");
        }

        [Test]
        public void should_wait_while_a_new_site_is_still_being_refreshed()
        {
            _series.Added = DateTime.UtcNow.AddMinutes(-2);
            _series.LastInfoSync = null;
            GivenFile("Site/scene.mp4");
            GivenMatch();

            Scan();

            _items[0].Status.Should().Be(WatchFolderItemStatus.Waiting);
            _items[0].Reason.Should().Be("WatchFolderReasonSiteAdded");
            VerifyImported(Times.Never());
        }

        [Test]
        public void should_wait_for_files_that_are_still_being_written()
        {
            GivenFile("new.mp4", old: false);
            GivenMatch();

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Waiting);
            Mocker.GetMock<IWatchFolderSeriesResolver>().Verify(s => s.Resolve(It.IsAny<WatchFolder>(), It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_ignore_non_video_files()
        {
            GivenFile("readme.nfo");
            GivenFile("cover.jpg");

            Scan();

            _items.Should().BeEmpty();
        }

        [Test]
        public void should_import_with_copy_mode_and_not_import_twice()
        {
            _watchFolder.ImportMode = WatchFolderImportMode.Copy;
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenDecision(true);

            Scan();
            Subject.Execute(new WatchFolderScanCommand { Force = true });

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Imported);
            _items.Single().Message.Should().Be("Site - Scene");
            _items.Single().Confidence.Should().Be(95);
            Mocker.GetMock<IImportApprovedEpisodes>().Verify(s => s.Import(It.IsAny<List<ImportDecision>>(), true, null, ImportMode.Copy), Times.Once());
        }

        [Test]
        public void should_not_retry_rejected_files_until_retry_interval_unless_forced()
        {
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenDecision(false, rejections: new ImportRejection(ImportRejectionReason.Unknown, "Not an upgrade"));

            Scan();
            Subject.Execute(new WatchFolderScanCommand());

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Rejected);
            _items.Single().Message.Should().Contain("Not an upgrade");
            Mocker.GetMock<IMakeImportDecision>().Verify(s => s.GetImportDecisions(It.IsAny<List<string>>(), _series, null, null, true), Times.Once());

            Subject.Execute(new WatchFolderScanCommand { Force = true });

            Mocker.GetMock<IMakeImportDecision>().Verify(s => s.GetImportDecisions(It.IsAny<List<string>>(), _series, null, null, true), Times.Exactly(2));
            VerifyImported(Times.Never());
        }

        [Test]
        public void should_put_unsure_match_in_review_queue()
        {
            _watchFolder.MinimumConfidence = 80;
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenDecision(true, "StashDbSearch");

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.NeedsReview);
            _items.Single().Reason.Should().Be("WatchFolderReasonLowConfidence");
            _items.Single().EpisodeId.Should().Be(11);
            _items.Single().Confidence.Should().Be(70);
            VerifyImported(Times.Never());
        }

        [Test]
        public void should_let_user_pick_when_several_scenes_fit()
        {
            GivenFile("Site/scene.mp4");
            GivenMatch();
            var localEpisode = GivenDecision(false, rejections: new ImportRejection(ImportRejectionReason.Unknown, "Unknown scene"));
            localEpisode.Episodes = new List<Episode>();
            localEpisode.CandidateEpisodes = new List<Episode> { new Episode { Id = 21 }, new Episode { Id = 22 } };

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.NeedsReview);
            _items.Single().Reason.Should().Be("WatchFolderReasonPickScene");
            _items.Single().CandidateEpisodeIds.Should().Be("21,22");
        }

        [Test]
        public void should_only_preview_imports_in_dry_run()
        {
            _watchFolder.DryRun = true;
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenDecision(true);

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Preview);
            _items.Single().Reason.Should().Be("WatchFolderReasonWouldImport");
            VerifyImported(Times.Never());

            // Dry run off: the next scan does it for real
            _watchFolder.DryRun = false;
            Subject.Execute(new WatchFolderScanCommand());

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Imported);
            VerifyImported(Times.Once());
        }

        [Test]
        public void should_replace_existing_file_when_new_one_is_bigger()
        {
            GivenFile("Site/scene.mp4");
            GivenMatch();
            var localEpisode = GivenDecision(false, rejections: new ImportRejection(ImportRejectionReason.NotQualityUpgrade, "Not an upgrade"));
            localEpisode.Size = 2000;
            localEpisode.Quality = new QualityModel(Quality.WEBDL1080p);
            localEpisode.Episodes[0].EpisodeFileId = 3;
            localEpisode.Episodes[0].EpisodeFile = new EpisodeFile { Id = 3, Size = 1000, Quality = new QualityModel(Quality.WEBDL1080p) };

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Imported);
            _items.Single().Reason.Should().Be("WatchFolderReasonReplaced");
            VerifyImported(Times.Once());
        }

        [Test]
        public void should_not_replace_existing_file_with_lower_resolution()
        {
            GivenFile("Site/scene.mp4");
            GivenMatch();
            var localEpisode = GivenDecision(false, rejections: new ImportRejection(ImportRejectionReason.NotQualityUpgrade, "Not an upgrade"));
            localEpisode.Size = 5000;
            localEpisode.Quality = new QualityModel(Quality.WEBDL720p);
            localEpisode.Episodes[0].EpisodeFileId = 3;
            localEpisode.Episodes[0].EpisodeFile = new EpisodeFile { Id = 3, Size = 1000, Quality = new QualityModel(Quality.WEBDL1080p) };

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Rejected);
            VerifyImported(Times.Never());
        }

        [Test]
        public void should_remove_folder_with_only_leftovers_after_move()
        {
            var file = GivenFile("Site 2015/scene.mp4");
            GivenFile("Site 2015/scene.nfo");
            GivenMatch();
            GivenDecision(true, onImport: () => File.Delete(file));

            Mocker.GetMock<NzbDrone.Common.Disk.IDiskProvider>()
                  .Setup(s => s.DeleteFolder(It.IsAny<string>(), true))
                  .Callback<string, bool>((p, r) => Directory.Delete(p, r));

            Scan();

            Directory.Exists(Path.Combine(_root, "Site 2015")).Should().BeFalse();
            Directory.Exists(_root).Should().BeTrue();
        }

        [Test]
        public void should_keep_folder_with_other_content_after_move()
        {
            var file = GivenFile("Site 2015/scene.mp4");
            GivenFile("Site 2015/photos.zip");
            GivenMatch();
            GivenDecision(true, onImport: () => File.Delete(file));

            Scan();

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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.MediaFiles.WatchFolders;
using NzbDrone.Core.Movies;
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
            var localEpisode = GivenDecision(false, rejections: new ImportRejection(ImportRejectionReason.InvalidSeasonOrEpisode, "Unknown scene"));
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

        [TestCase("Performers")]
        [TestCase("TitleWords")]
        public void should_ask_before_replacing_a_file_on_a_likely_match(string matchedBy)
        {
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenDecision(true, matchedBy).Episodes[0].EpisodeFileId = 3;

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.NeedsReview);
            _items.Single().Reason.Should().Be("WatchFolderReasonReplaceUnsure");
            _items.Single().EpisodeId.Should().Be(11);
            VerifyImported(Times.Never());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_see_that_library_has_the_video_when_site_or_scene_is_unknown(bool siteKnown)
        {
            var file = GivenFile("Site/scene.mp4");
            Mocker.GetMock<IConfigService>().SetupGet(s => s.RejectDuplicateVideos).Returns(true);
            Mocker.GetMock<IVideoHashService>().Setup(s => s.TryComputeHash(file)).Returns("abc");
            Mocker.GetMock<IVideoHashService>().Setup(s => s.FindDuplicates("abc", file)).Returns(new List<EpisodeFile> { new EpisodeFile { RelativePath = "have.mp4", Size = 100 } });

            if (siteKnown)
            {
                GivenMatch();
                GivenDecision(false, rejections: new ImportRejection(ImportRejectionReason.InvalidSeasonOrEpisode, "No scene")).Episodes.Clear();
            }
            else
            {
                GivenNoMatch("FileName");
            }

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.InLibrary);
            _items.Single().Reason.Should().Be("WatchFolderReasonSameVideo");
            _items.Single().Message.Should().Be("have.mp4");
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

            _items.Single().Status.Should().Be(WatchFolderItemStatus.InLibrary);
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

        private void GivenUnknownScene(List<Episode> candidates, params Episode[] siteScenes)
        {
            var localEpisode = GivenDecision(false, rejections: new ImportRejection(ImportRejectionReason.InvalidSeasonOrEpisode, "No scene"));
            localEpisode.Episodes = new List<Episode>();
            localEpisode.CandidateEpisodes = candidates;
            localEpisode.MediaInfo = new MediaInfoModel { RunTime = TimeSpan.FromMinutes(24) };
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(5)).Returns(siteScenes.ToList());
        }

        [Test]
        public void should_preselect_candidate_with_the_same_length()
        {
            GivenFile("Site/Site - Haley Reed.mp4");
            GivenMatch();
            GivenUnknownScene(new List<Episode> { new Episode { Id = 21, Runtime = 40 }, new Episode { Id = 22, Runtime = 24 } });

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.NeedsReview);
            _items.Single().EpisodeId.Should().Be(22);
            _items.Single().CandidateEpisodeIds.Should().Be("22,21");
        }

        [Test]
        public void should_say_that_scene_is_unknown()
        {
            GivenFile("Site/Site - Luna Rose.mp4");
            GivenMatch();
            GivenUnknownScene(new List<Episode>(), new Episode { Id = 31, Title = "Something else", Runtime = 60 });

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Rejected);
            _items.Single().Reason.Should().Be("WatchFolderReasonSceneNotFound");
            _items.Single().Message.Should().Be("Site (1 scenes)");
        }

        [Test]
        public void should_offer_closest_scenes_without_choosing_one()
        {
            GivenFile("Site/Site - Wine Flaming.mp4");
            GivenMatch();
            GivenUnknownScene(new List<Episode>(), new Episode { Id = 31, Title = "Pool", Runtime = 24, Actors = new List<Actor> { new Actor { Name = "Wine Flame" } } });

            Scan();

            _items.Single().Reason.Should().Be("WatchFolderReasonClosestScenes");
            _items.Single().CandidateEpisodeIds.Should().Be("31");
            _items.Single().EpisodeId.Should().BeNull();
        }

        [Test]
        public void should_say_that_site_has_no_scenes()
        {
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenUnknownScene(new List<Episode>());

            Scan();

            _items.Single().Reason.Should().Be("WatchFolderReasonSiteHasNoScenes");
        }

        [TestCase(ImportRejectionReason.DuplicateVideo, WatchFolderItemStatus.InLibrary, "WatchFolderReasonSameVideo")]
        [TestCase(ImportRejectionReason.NotCustomFormatUpgrade, WatchFolderItemStatus.InLibrary, "WatchFolderReasonBetterFile")]
        [TestCase(ImportRejectionReason.Sample, WatchFolderItemStatus.Rejected, "WatchFolderReasonSample")]
        [TestCase(ImportRejectionReason.MinimumFreeSpace, WatchFolderItemStatus.Failed, "WatchFolderReasonNoSpace")]
        [TestCase(ImportRejectionReason.Error, WatchFolderItemStatus.Failed, "WatchFolderReasonImportFailed")]
        public void should_explain_rejection(ImportRejectionReason rejection, WatchFolderItemStatus status, string reason)
        {
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenDecision(false, rejections: new ImportRejection(rejection, "The facts"));

            Scan();

            _items.Single().Status.Should().Be(status);
            _items.Single().Reason.Should().Be(reason);
            _items.Single().Message.Should().Be("The facts");
        }

        [Test]
        public void should_fail_with_the_error_when_file_can_not_be_moved()
        {
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenDecision(true);
            Mocker.GetMock<IImportApprovedEpisodes>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), true, null, It.IsAny<ImportMode>()))
                  .Returns<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, n, c, m) => new List<ImportResult> { new ImportResult(d[0], "Failed to import episode: disk full") });

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Failed);
            _items.Single().Reason.Should().Be("WatchFolderReasonMoveFailed");
            _items.Single().Message.Should().Contain("disk full");
        }

        [TestCase("WatchFolderReasonSiteLookupFailed", WatchFolderItemStatus.Failed)]
        [TestCase("WatchFolderReasonSiteLimit", WatchFolderItemStatus.Waiting)]
        public void should_say_why_site_could_not_be_added(string problem, WatchFolderItemStatus status)
        {
            _watchFolder.AutoAddSites = true;
            GivenFile("NewSite/scene.mp4");
            GivenNoMatch();
            Mocker.GetMock<IWatchFolderSiteAdder>()
                  .Setup(s => s.TryAddSite(_watchFolder, It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), false))
                  .Returns(new WatchFolderSiteAddResult { Problem = problem, ProblemDetail = "detail" });

            Scan();

            _items.Single().Status.Should().Be(status);
            _items.Single().Reason.Should().Be(problem);
            _items.Single().Message.Should().Be("detail");
        }

        [Test]
        public void should_say_when_video_hash_lookup_failed()
        {
            GivenFile("x/scene.mp4");
            Mocker.GetMock<IWatchFolderSeriesResolver>()
                  .Setup(s => s.Resolve(It.IsAny<WatchFolder>(), It.IsAny<string>()))
                  .Returns(new WatchFolderMatch { HashLookupError = "status 429" });

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Failed);
            _items.Single().Reason.Should().Be("WatchFolderReasonHashLookupFailed");
        }

        private Episode GivenMovie(bool inLibrary, string matchedBy = MovieMatch.ByTitle)
        {
            var movie = new Episode { Id = 21, SeriesId = 5, TvdbId = 77, ItemType = EpisodeItemType.Movie, Title = "Foo Bar" };
            var candidate = new MovieCandidate { Movie = inLibrary ? movie : null, Studio = inLibrary ? _series : null, Info = new MovieInfo { TpdbId = 77, Title = "Foo Bar", StudioTitle = "Site" } };

            _watchFolder.ImportMovies = true;
            Mocker.GetMock<IMovieMatchService>().Setup(s => s.MatchAnywhere(It.IsAny<string>(), It.IsAny<string>())).Returns(new MovieMatch { Match = candidate, MatchedBy = matchedBy });
            Mocker.GetMock<IMovieService>().Setup(s => s.AddMovie(It.IsAny<MovieInfo>(), It.IsAny<AddMovieOptions>())).Returns(movie);
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(5)).Returns(_series);

            GivenDecision(true, matchedBy).Episodes = new List<Episode> { movie };

            return movie;
        }

        private void VerifyMovieAdded(Times times)
        {
            Mocker.GetMock<IMovieService>().Verify(s => s.AddMovie(It.IsAny<MovieInfo>(), It.IsAny<AddMovieOptions>()), times);
        }

        [Test]
        public void should_add_and_import_a_movie()
        {
            GivenFile("Foo.Bar.2011.mp4");
            GivenNoMatch();
            GivenMovie(false);

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Imported);
            _items.Single().EpisodeId.Should().Be(21);
            _items.Single().MatchedBy.Should().Be(MovieMatch.ByTitle);
            VerifyMovieAdded(Times.Once());
            Mocker.GetMock<IMovieService>().Verify(s => s.SetMonitored(21, true), Times.Once());
        }

        [Test]
        public void should_import_a_movie_that_is_in_the_library_without_adding_it()
        {
            GivenFile("Foo.Bar.2011.mp4");
            GivenNoMatch();
            GivenMovie(true);

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Imported);
            VerifyMovieAdded(Times.Never());
            Mocker.GetMock<IMovieService>().Verify(s => s.SetMonitored(It.IsAny<int>(), It.IsAny<bool>()), Times.Never());
        }

        [TestCase(MovieMatch.ByTitle, WatchFolderItemStatus.NeedsReview)]
        [TestCase(MovieMatch.ByHash, WatchFolderItemStatus.Imported)]
        public void should_only_replace_the_file_of_a_movie_when_the_hash_matches(string matchedBy, WatchFolderItemStatus status)
        {
            GivenFile("Foo.Bar.mp4");
            GivenNoMatch();
            GivenMovie(true, matchedBy).EpisodeFileId = 9;

            Scan();

            _items.Single().Status.Should().Be(status);
            VerifyImported(status == WatchFolderItemStatus.Imported ? Times.Once() : Times.Never());
        }

        [Test]
        public void should_not_look_for_movies_when_that_is_off()
        {
            GivenFile("Foo.Bar.2011.mp4");
            GivenNoMatch();
            GivenMovie(false);
            _watchFolder.ImportMovies = false;

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.NoMatch);
            Mocker.GetMock<IMovieMatchService>().Verify(s => s.MatchAnywhere(It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_not_look_for_a_movie_when_a_scene_matches()
        {
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenMovie(false);
            GivenDecision(true);

            Scan();

            _items.Single().EpisodeId.Should().Be(11);
            Mocker.GetMock<IMovieMatchService>().Verify(s => s.MatchAnywhere(It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_only_preview_a_movie_in_dry_run()
        {
            GivenFile("Foo.Bar.2011.mp4");
            GivenNoMatch();
            GivenMovie(false);
            _watchFolder.DryRun = true;

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Preview);
            _items.Single().Reason.Should().Be("WatchFolderReasonWouldAddMovie");
            VerifyMovieAdded(Times.Never());
            VerifyImported(Times.Never());
        }

        [Test]
        public void should_ask_when_the_title_is_below_the_minimum_confidence()
        {
            GivenFile("Foo.Bar.2011.mp4");
            GivenNoMatch();
            GivenMovie(false);
            _watchFolder.MinimumConfidence = 95;

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.NeedsReview);
            VerifyMovieAdded(Times.Never());
            VerifyImported(Times.Never());
        }

        [Test]
        public void should_ask_when_it_is_unsure_which_movie_it_is()
        {
            GivenFile("Foo.Bar.2011.mp4");
            GivenNoMatch();
            var movie = GivenMovie(true);
            Mocker.GetMock<IMovieMatchService>()
                  .Setup(s => s.MatchAnywhere(It.IsAny<string>(), It.IsAny<string>()))
                  .Returns(new MovieMatch { Candidates = new List<MovieCandidate> { new MovieCandidate { Movie = movie, Studio = _series } } });

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.NeedsReview);
            _items.Single().Reason.Should().Be("WatchFolderReasonMovieUnsure");
            _items.Single().CandidateEpisodeIds.Should().Be("21");
        }

        [Test]
        public void should_try_a_movie_when_the_site_has_no_such_scene()
        {
            GivenFile("Site/Foo.Bar.2011.mp4");
            GivenMatch();
            GivenMovie(true);
            var movieDecision = new ImportDecision(new LocalEpisode { Episodes = new List<Episode> { new Episode { Id = 21, SeriesId = 5, ItemType = EpisodeItemType.Movie, Title = "Foo Bar" } } });
            var sceneDecision = new ImportDecision(new LocalEpisode { Episodes = new List<Episode>() }, new ImportRejection(ImportRejectionReason.InvalidSeasonOrEpisode, "Invalid"));

            Mocker.GetMock<IMakeImportDecision>()
                  .SetupSequence(s => s.GetImportDecisions(It.IsAny<List<string>>(), It.IsAny<Series>(), null, null, true))
                  .Returns(new List<ImportDecision> { sceneDecision })
                  .Returns(new List<ImportDecision> { movieDecision });

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Imported);
            _items.Single().EpisodeId.Should().Be(21);
        }

        [Test]
        public void should_report_that_a_movie_could_not_be_added()
        {
            GivenFile("Foo.Bar.2011.mp4");
            GivenNoMatch();
            GivenMovie(false);
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.AddMovie(It.IsAny<MovieInfo>(), It.IsAny<AddMovieOptions>()))
                  .Throws(new NzbDroneClientException(HttpStatusCode.BadRequest, "no root folder"));

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Failed);
            _items.Single().Message.Should().Contain("no root folder");
            VerifyImported(Times.Never());
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_report_that_the_movie_lookup_failed()
        {
            GivenFile("Foo.Bar.2011.mp4");
            GivenNoMatch();
            _watchFolder.ImportMovies = true;
            Mocker.GetMock<IMovieMatchService>().Setup(s => s.MatchAnywhere(It.IsAny<string>(), It.IsAny<string>())).Returns(new MovieMatch { LookupError = "status 429" });

            Scan();

            _items.Single().Status.Should().Be(WatchFolderItemStatus.Failed);
            _items.Single().Reason.Should().Be("WatchFolderReasonMovieLookupFailed");
        }

        [TestCase(false, false, WatchFolderItemStatus.Rejected, "WatchFolderReasonSiteHasNoScenes")]
        [TestCase(true, false, WatchFolderItemStatus.Waiting, "WatchFolderReasonSiteAdded")]
        [TestCase(true, true, WatchFolderItemStatus.Preview, "WatchFolderReasonWouldAddSite")]
        public void should_add_the_scenes_of_a_movie_studio_when_sites_may_be_added(bool autoAddSites, bool dryRun, WatchFolderItemStatus status, string reason)
        {
            _watchFolder.AutoAddSites = autoAddSites;
            _watchFolder.DryRun = dryRun;
            _series.MoviesOnly = true;
            _series.Added = DateTime.UtcNow;
            GivenFile("Site/scene.mp4");
            GivenMatch();
            GivenUnknownScene(new List<Episode>());
            Mocker.GetMock<IWatchFolderSiteAdder>()
                  .Setup(s => s.TryAddScenes(_watchFolder, _series, dryRun))
                  .Returns(new WatchFolderSiteAddResult { Series = _series, IsNew = true });

            Scan();

            _items.Single().Status.Should().Be(status);
            _items.Single().Reason.Should().Be(reason);
            VerifyImported(Times.Never());
        }
    }
}

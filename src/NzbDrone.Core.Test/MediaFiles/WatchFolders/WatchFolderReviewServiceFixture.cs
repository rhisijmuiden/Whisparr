using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Download;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.MediaFiles.WatchFolders;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.MediaFiles.WatchFolders
{
    [TestFixture]
    public class WatchFolderReviewServiceFixture : CoreTest<WatchFolderReviewService>
    {
        private string _root;
        private string _file;
        private WatchFolderItem _item;
        private List<WatchFolderRule> _rules;

        [SetUp]
        public void Setup()
        {
            _root = Path.Combine(TempFolder, "watch");
            _file = Path.Combine(_root, "Mixed", "clip.mp4");
            Directory.CreateDirectory(Path.GetDirectoryName(_file));
            File.WriteAllBytes(_file, new byte[10]);

            _item = new WatchFolderItem { Id = 1, WatchFolderId = 2, Path = _file, Status = WatchFolderItemStatus.NeedsReview, EpisodeId = 11, CandidateEpisodeIds = "11,12" };
            _rules = new List<WatchFolderRule>();

            Mocker.GetMock<IWatchFolderItemRepository>().Setup(s => s.Get(1)).Returns(_item);
            Mocker.GetMock<IWatchFolderService>().Setup(s => s.Get(2)).Returns(new WatchFolder { Id = 2, Path = _root, ImportMode = WatchFolderImportMode.Move });
            Mocker.GetMock<IWatchFolderRuleRepository>().Setup(s => s.GetByWatchFolder(2)).Returns(_rules);
            Mocker.GetMock<IWatchFolderRuleRepository>().Setup(s => s.Insert(It.IsAny<WatchFolderRule>())).Callback<WatchFolderRule>(r => _rules.Add(r));

            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisode(12)).Returns(new Episode { Id = 12, SeriesId = 5, Title = "Other" });
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(5)).Returns(new Series { Id = 5, Title = "Site" });

            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), It.IsAny<Series>(), null, null, true))
                  .Returns(new List<ImportDecision> { new ImportDecision(new LocalEpisode { Path = _file }, new ImportRejection(ImportRejectionReason.Unknown, "no scene")) });

            Mocker.GetMock<IImportApprovedEpisodes>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), true, null, ImportMode.Move))
                  .Returns<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, n, c, m) => new List<ImportResult> { new ImportResult(d[0], new EpisodeFile()) });
        }

        [Test]
        public void should_import_chosen_scene_and_remember_folder()
        {
            var item = Subject.Approve(1, 12, true);

            item.Status.Should().Be(WatchFolderItemStatus.Imported);
            item.EpisodeId.Should().Be(12);
            Mocker.GetMock<IImportApprovedEpisodes>()
                  .Verify(s => s.Import(It.Is<List<ImportDecision>>(d => d[0].Approved && d[0].LocalEpisode.Episodes[0].Id == 12), true, null, ImportMode.Move), Times.Once());

            _rules.Should().ContainSingle();
            _rules[0].SeriesId.Should().Be(5);
            _rules[0].FolderPath.Should().Be(Path.GetDirectoryName(_file));
        }

        [Test]
        public void should_not_learn_rule_for_watch_folder_root()
        {
            var file = Path.Combine(_root, "loose.mp4");
            File.WriteAllBytes(file, new byte[10]);
            _item.Path = file;

            Subject.Approve(1, 12, true);

            _rules.Should().BeEmpty();
        }

        [Test]
        public void should_not_learn_when_asked_not_to()
        {
            Subject.Approve(1, 12, false);

            _rules.Should().BeEmpty();
        }

        private string GivenDuplicate(bool libraryFileExists = true)
        {
            var library = Path.Combine(TempFolder, "library");
            Directory.CreateDirectory(library);
            var kept = Path.Combine(library, "kept.mp4");

            if (libraryFileExists)
            {
                File.WriteAllBytes(kept, new byte[10]);
            }

            _item.Status = WatchFolderItemStatus.InLibrary;
            _item.Reason = "WatchFolderReasonSameVideo";
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetAllSeriesPaths()).Returns(new Dictionary<int, string> { { 5, library } });
            Mocker.GetMock<IVideoHashService>().Setup(s => s.TryComputeHash(_file)).Returns("abc");
            Mocker.GetMock<IVideoHashService>().Setup(s => s.FindDuplicates("abc", _file)).Returns(new List<EpisodeFile> { new EpisodeFile { SeriesId = 5, RelativePath = "kept.mp4", Size = 10 } });

            return kept;
        }

        private void VerifyDeleted(Times times)
        {
            Mocker.GetMock<IRecycleBinProvider>().Verify(s => s.DeleteFile(It.IsAny<string>(), It.IsAny<string>()), times);
        }

        [Test]
        public void should_remove_duplicate_that_is_still_in_library()
        {
            GivenDuplicate();

            Subject.RemoveDuplicate(1);

            Mocker.GetMock<IRecycleBinProvider>().Verify(s => s.DeleteFile(_file, It.IsAny<string>()), Times.Once());
            Mocker.GetMock<IWatchFolderItemRepository>().Verify(s => s.Delete(1), Times.Once());
        }

        [Test]
        public void should_keep_file_when_library_path_is_the_same_file()
        {
            GivenDuplicate(false);
            Directory.Delete(Path.Combine(TempFolder, "library"));

            try
            {
                Directory.CreateSymbolicLink(Path.Combine(TempFolder, "library"), Path.GetDirectoryName(_file));
            }
            catch (IOException)
            {
                Assert.Ignore("No right to create links here");
            }

            Mocker.GetMock<IVideoHashService>().Setup(s => s.FindDuplicates("abc", _file)).Returns(new List<EpisodeFile> { new EpisodeFile { SeriesId = 5, RelativePath = "clip.mp4", Size = 10 } });

            Assert.Throws<NzbDroneClientException>(() => Subject.RemoveDuplicate(1));
            VerifyDeleted(Times.Never());
            File.Exists(_file).Should().BeTrue();
        }

        [Test]
        public void should_keep_file_when_library_copy_has_other_content()
        {
            File.WriteAllBytes(GivenDuplicate(), new byte[] { 0, 0, 0, 0, 1, 0, 0, 0, 0, 0 });

            Assert.Throws<NzbDroneClientException>(() => Subject.RemoveDuplicate(1));
            VerifyDeleted(Times.Never());
            File.Exists(_file).Should().BeTrue();
        }

        [Test]
        public void should_keep_file_when_library_no_longer_has_it()
        {
            GivenDuplicate(false);

            Assert.Throws<NzbDroneClientException>(() => Subject.RemoveDuplicate(1));
            VerifyDeleted(Times.Never());
        }

        [Test]
        public void should_never_remove_file_that_is_not_a_duplicate()
        {
            GivenDuplicate();
            _item.Status = WatchFolderItemStatus.Rejected;

            Assert.Throws<NzbDroneClientException>(() => Subject.RemoveDuplicate(1));
            VerifyDeleted(Times.Never());
        }

        [Test]
        public void should_never_remove_file_outside_watch_folder()
        {
            GivenDuplicate();
            _item.Path = Path.Combine(TempFolder, "elsewhere.mp4");

            Assert.Throws<NzbDroneClientException>(() => Subject.RemoveDuplicate(1));
            VerifyDeleted(Times.Never());
        }

        [Test]
        public void should_search_scenes_of_the_site_by_title_and_performer()
        {
            _item.SeriesId = 5;
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(5)).Returns(new List<Episode>
            {
                new Episode { Id = 1, Title = "Pool Party", Actors = new List<Actor> { new Actor { Name = "Haley Reed" } } },
                new Episode { Id = 2, Title = "Pool Party" }
            });

            Subject.SearchScenes(1, "haley pool").Should().ContainSingle().Which.Id.Should().Be(1);
            Subject.SearchScenes(1, " ").Should().BeEmpty();
        }
    }
}

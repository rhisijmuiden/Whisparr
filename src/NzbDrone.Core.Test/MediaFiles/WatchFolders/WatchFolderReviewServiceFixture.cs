using System.Collections.Generic;
using System.IO;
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
    }
}

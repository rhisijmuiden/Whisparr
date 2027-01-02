using System.Collections.Generic;
using System.Linq;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.ImportLists;
using NzbDrone.Core.ImportLists.Exclusions;
using NzbDrone.Core.ImportLists.TPDb;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Performers;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.ImportListTests
{
    public class ImportListSyncServiceFixture : CoreTest<ImportListSyncService>
    {
        private List<ImportListItemInfo> _importListReports;

        [SetUp]
        public void SetUp()
        {
            var importListItem1 = new ImportListItemInfo
            {
                Title = "Breaking Bad"
            };

            _importListReports = new List<ImportListItemInfo> { importListItem1 };

            var mockImportList = new Mock<IImportList>();

            Mocker.GetMock<ISeriesService>()
                  .Setup(v => v.AllSeriesTvdbIds())
                  .Returns(new List<int>());

            Mocker.GetMock<ISearchForNewSeries>()
                  .Setup(v => v.SearchForNewSeries(It.IsAny<string>()))
                  .Returns(new List<Series>());

            Mocker.GetMock<IImportListFactory>()
                  .Setup(v => v.All())
                  .Returns(new List<ImportListDefinition> { new ImportListDefinition { ShouldMonitor = ImportListMonitorTypes.EntireSite } });

            Mocker.GetMock<IImportListFactory>()
                .Setup(v => v.AutomaticAddEnabled(It.IsAny<bool>()))
                .Returns(new List<IImportList> { mockImportList.Object });

            Mocker.GetMock<IFetchAndParseImportList>()
                  .Setup(v => v.Fetch())
                  .Returns(_importListReports);

            Mocker.GetMock<IImportListExclusionService>()
                  .Setup(v => v.All())
                  .Returns(new List<ImportListExclusion>());
        }

        private void WithTvdbId()
        {
            _importListReports.First().TpdbSiteId = 81189;
        }

        private void WithExistingSeries()
        {
            Mocker.GetMock<ISeriesService>()
                  .Setup(v => v.AllSeriesTvdbIds())
                  .Returns(new List<int> { _importListReports.First().TpdbSiteId });
        }

        private void WithExcludedSeries()
        {
            Mocker.GetMock<IImportListExclusionService>()
                  .Setup(v => v.All())
                  .Returns(new List<ImportListExclusion>
                    {
                      new ImportListExclusion
                        {
                          TvdbId = 81189
                        }
                    });
        }

        private void WithMonitorType(ImportListMonitorTypes monitor)
        {
            Mocker.GetMock<IImportListFactory>()
                  .Setup(v => v.All())
                  .Returns(new List<ImportListDefinition> { new ImportListDefinition { ShouldMonitor = monitor } });
        }

        [Test]
        public void should_search_if_series_title_and_no_series_id()
        {
            Subject.Execute(new ImportListSyncCommand());

            Mocker.GetMock<ISearchForNewSeries>()
                  .Verify(v => v.SearchForNewSeries(It.IsAny<string>()), Times.Once());
        }

        [Test]
        public void should_not_search_if_series_title_and_series_id()
        {
            WithTvdbId();
            Subject.Execute(new ImportListSyncCommand());

            Mocker.GetMock<ISearchForNewSeries>()
                  .Verify(v => v.SearchForNewSeries(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_not_add_if_existing_series()
        {
            WithTvdbId();
            WithExistingSeries();

            Subject.Execute(new ImportListSyncCommand());

            Mocker.GetMock<IAddSeriesService>()
                  .Verify(v => v.AddSeries(It.Is<List<Series>>(t => t.Count == 0), It.IsAny<bool>()));
        }

        [TestCase(ImportListMonitorTypes.None, false)]
        [TestCase(ImportListMonitorTypes.EntireSite, true)]
        public void should_add_if_not_existing_series(ImportListMonitorTypes monitor, bool expectedSeriesMonitored)
        {
            WithTvdbId();
            WithMonitorType(monitor);

            Subject.Execute(new ImportListSyncCommand());

            Mocker.GetMock<IAddSeriesService>()
                  .Verify(v => v.AddSeries(It.Is<List<Series>>(t => t.Count == 1 && t.First().Monitored == expectedSeriesMonitored), It.IsAny<bool>()));
        }

        [Test]
        public void should_not_add_if_excluded_series()
        {
            WithTvdbId();
            WithExcludedSeries();

            Subject.Execute(new ImportListSyncCommand());

            Mocker.GetMock<IAddSeriesService>()
                  .Verify(v => v.AddSeries(It.Is<List<Series>>(t => t.Count == 0), It.IsAny<bool>()));
        }

        [Test]
        public void should_not_fetch_if_no_lists_are_enabled()
        {
            Mocker.GetMock<IImportListFactory>()
                .Setup(v => v.AutomaticAddEnabled(It.IsAny<bool>()))
                .Returns(new List<IImportList>());

            Subject.Execute(new ImportListSyncCommand());

            Mocker.GetMock<IFetchAndParseImportList>()
                .Verify(v => v.Fetch(), Times.Never);
        }

        [Test]
        public void should_not_process_if_no_items_are_returned()
        {
            Mocker.GetMock<IFetchAndParseImportList>()
                .Setup(v => v.Fetch())
                .Returns(new List<ImportListItemInfo>());

            Subject.Execute(new ImportListSyncCommand());

            Mocker.GetMock<IImportListExclusionService>()
                .Verify(v => v.All(), Times.Never);
        }

        private ImportListDefinition GivenFollowedPerformer(bool ownFolder)
        {
            var definition = new ImportListDefinition
            {
                Id = 9,
                Name = "Follow: Jane Doe",
                EnableAutomaticAdd = true,
                Settings = new TPDbPerformerSettings { PerformerId = "jane-id", OwnFolder = ownFolder }
            };

            var list = new Mock<IImportList>();
            list.SetupGet(l => l.Definition).Returns(definition);

            Mocker.GetMock<IImportListFactory>().Setup(v => v.Get(9)).Returns(definition);
            Mocker.GetMock<IImportListFactory>().Setup(v => v.AutomaticAddEnabled(It.IsAny<bool>())).Returns(new List<IImportList> { list.Object });
            Mocker.GetMock<IFetchAndParseImportList>().Setup(v => v.FetchSingleList(definition)).Returns(_importListReports);

            return definition;
        }

        [Test]
        public void should_make_the_folder_of_a_followed_performer()
        {
            var definition = GivenFollowedPerformer(true);
            _importListReports.Clear();

            Subject.Execute(new ImportListSyncCommand());

            Mocker.GetMock<IPerformerFolderService>().Verify(v => v.EnsureFolder(definition), Times.Once());
            Mocker.GetMock<IAddSeriesService>().Verify(v => v.AddSeries(It.Is<List<Series>>(l => l.Any()), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_continue_when_the_folder_of_one_performer_fails()
        {
            var definition = GivenFollowedPerformer(true);
            Mocker.GetMock<IPerformerFolderService>().Setup(v => v.EnsureFolder(definition)).Throws(new System.IO.IOException("disk"));

            Subject.Execute(new ImportListSyncCommand());

            Mocker.GetMock<IFetchAndParseImportList>().Verify(v => v.Fetch(), Times.Once());
            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_refresh_the_folder_instead_of_adding_sites()
        {
            var definition = GivenFollowedPerformer(true);

            Subject.Execute(new ImportListSyncCommand(9));

            Mocker.GetMock<IPerformerFolderService>().Verify(v => v.Refresh(definition), Times.Once());
            Mocker.GetMock<IFetchAndParseImportList>().Verify(v => v.FetchSingleList(It.IsAny<ImportListDefinition>()), Times.Never());
        }

        [Test]
        public void should_still_add_sites_when_own_folder_is_off()
        {
            var definition = GivenFollowedPerformer(false);

            Subject.Execute(new ImportListSyncCommand(9));

            Mocker.GetMock<IPerformerFolderService>().Verify(v => v.Refresh(It.IsAny<ImportListDefinition>()), Times.Never());
            Mocker.GetMock<IFetchAndParseImportList>().Verify(v => v.FetchSingleList(definition), Times.Once());
        }
    }
}

using System.Collections.Generic;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.ImportLists;
using NzbDrone.Core.ImportLists.TPDb;
using NzbDrone.Core.Performers;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Events;

namespace NzbDrone.Core.Test.ImportListTests.TPDb
{
    [TestFixture]
    public class PerformerUnfollowFixture : CoreTest<PerformerFollowService>
    {
        private ImportListDefinition _follow;

        [SetUp]
        public void Setup()
        {
            _follow = new ImportListDefinition
            {
                Id = 9,
                Implementation = nameof(TPDbPerformer),
                Settings = new TPDbPerformerSettings { PerformerId = "JANE-ID", PerformerName = "Jane Doe" }
            };

            Mocker.GetMock<IImportListFactory>().Setup(f => f.All()).Returns(new List<ImportListDefinition> { _follow });
            Mocker.GetMock<IImportListFactory>().Setup(f => f.Find(9)).Returns(_follow);
        }

        [Test]
        public void should_release_folder_when_unfollowing()
        {
            Subject.Unfollow(9);

            Mocker.GetMock<IImportListFactory>().Verify(f => f.Delete(9), Times.Once());
            Mocker.GetMock<IPerformerFolderService>().Verify(f => f.Release("JANE-ID"), Times.Once());
        }

        [TestCase("jane-id", 1)]
        [TestCase("mary-id", 0)]
        [TestCase(null, 0)]
        public void should_only_unfollow_performer_of_the_deleted_folder(string performerId, int times)
        {
            Subject.Handle(new SeriesDeletedEvent(new List<Series> { new Series { PerformerId = performerId } }, false, false));

            Mocker.GetMock<IImportListFactory>().Verify(f => f.Delete(9), Times.Exactly(times));
        }
    }
}

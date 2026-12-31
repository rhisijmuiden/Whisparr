using System;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MetadataSource.SiteCatalog;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MetadataSource.SiteCatalog
{
    [TestFixture]
    public class SiteCatalogRepositoryFixture : DbTest<SiteCatalogRepository, SiteCatalogEntry>
    {
        [SetUp]
        public void Setup()
        {
            Db.InsertMany(Enumerable.Range(1, 5).Select(i => new SiteCatalogEntry { TpdbId = i * 10, Title = "Site " + i, Language = "eng", ListedAt = DateTime.UtcNow }).ToList());
        }

        [Test]
        public void should_only_return_the_asked_sites()
        {
            var entries = Subject.FindByTpdbIds(new[] { 10, 30, 30, 1 });

            entries.Select(e => e.TpdbId).Should().BeEquivalentTo(new[] { 10, 30 });
            entries.Should().OnlyContain(e => e.Language == "eng");
        }

        [Test]
        public void should_return_nothing_without_ids()
        {
            Subject.FindByTpdbIds(Array.Empty<int>()).Should().BeEmpty();
        }

        [Test]
        public void should_accept_more_ids_than_sqlite_has_parameters()
        {
            Subject.FindByTpdbIds(Enumerable.Range(1, 40000)).Should().HaveCount(5);
        }
    }
}

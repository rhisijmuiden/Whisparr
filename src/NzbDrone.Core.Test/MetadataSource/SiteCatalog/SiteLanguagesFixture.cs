using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MetadataSource.SiteCatalog;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MetadataSource.SiteCatalog
{
    [TestFixture]
    public class SiteLanguagesFixture : CoreTest<SiteCatalogService>
    {
        [Test]
        public void should_give_known_languages_without_reading_the_whole_catalog()
        {
            Mocker.GetMock<ISiteCatalogRepository>()
                  .Setup(s => s.FindByTpdbIds(It.IsAny<IEnumerable<int>>()))
                  .Returns(new List<SiteCatalogEntry>
                  {
                      new SiteCatalogEntry { TpdbId = 1, Language = "ENG" },
                      new SiteCatalogEntry { TpdbId = 2, Language = null },
                      new SiteCatalogEntry { TpdbId = 3, Language = "und" }
                  });

            Subject.GetLanguages(new[] { 1, 2, 3, 4 }).Should().Equal(new Dictionary<int, string> { { 1, "en" } });

            Mocker.GetMock<ISiteCatalogRepository>().Verify(s => s.All(), Times.Never());
        }

        [Test]
        public void should_normalize_a_list_of_languages()
        {
            SiteCatalogService.NormalizeLanguages(new[] { "eng", "und", null, " ", "EN", "dut", "tlh" }).Should().Equal("en", "nl", "tlh");
            SiteCatalogService.NormalizeLanguages(null).Should().BeEmpty();
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.IndexerSearchTests
{
    [TestFixture]
    public class SiteRipSearchCriteriaFixture : CoreTest
    {
        private SiteRipSearchCriteria _criteria;

        [SetUp]
        public void Setup()
        {
            _criteria = new SiteRipSearchCriteria
            {
                Series = new Series { Title = "Blacked Raw", TitleSlug = "blacked-raw" },
                SceneTitles = new List<string> { "Blacked Raw", "blacked-raw" },
                Episodes = new List<Episode>()
            };
        }

        [TestCase("BlackedRaw.SiteRip.2015-2023.1080p")]
        [TestCase("Blacked Raw - Site Rip [720p]")]
        [TestCase("blacked.raw.complete.collection.XXX")]
        [TestCase("BlackedRaw MegaPack 2019 - 2020")]
        [TestCase("[SiteRip] BlackedRaw.com")]
        public void should_accept_site_rips_of_site(string title)
        {
            _criteria.IsSiteRipFor(title).Should().BeTrue();
        }

        [TestCase("BlackedRaw.23.05.01.Jane.Doe.XXX.1080p")]
        [TestCase("Tushy.SiteRip.2015-2023.1080p")]
        [TestCase("")]
        public void should_reject_non_site_rips_or_other_sites(string title)
        {
            _criteria.IsSiteRipFor(title).Should().BeFalse();
        }

        [Test]
        public void should_build_search_terms_per_title_and_keyword()
        {
            var terms = _criteria.GetSearchTerms().ToList();

            terms.Should().Contain("Blacked Raw siterip");
            terms.Should().Contain("blacked-raw site rip");
            terms.Should().OnlyHaveUniqueItems();
        }
    }
}

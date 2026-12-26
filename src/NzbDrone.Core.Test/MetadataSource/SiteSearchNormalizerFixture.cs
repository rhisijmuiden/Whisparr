using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.MetadataSource
{
    [TestFixture]
    public class SiteSearchNormalizerFixture : CoreTest
    {
        [TestCase("Blacked Raw", "blackedraw")]
        [TestCase("BLACKED.raw", "blackedraw")]
        [TestCase("Mom's Teach Sex", "momsteachsex")]
        [TestCase("Tushy & Friends", "tushyandfriends")]
        [TestCase("Café Porn", "cafeporn")]
        public void should_compact(string input, string expected)
        {
            SiteSearchNormalizer.Compact(input).Should().Be(expected);
        }

        [TestCase("www.blackedraw.com", "blackedraw")]
        [TestCase("https://www.brazzers.com/videos", "brazzers")]
        [TestCase("Blacked-Raw", "Blacked Raw")]
        [TestCase("Vixen (2014)", "Vixen")]
        [TestCase("Brazzers_Exxtra", "Brazzers Exxtra")]
        public void should_clean(string input, string expected)
        {
            SiteSearchNormalizer.Clean(input).Should().Be(expected);
        }

        [Test]
        public void should_split_camel_case_into_variant()
        {
            SiteSearchNormalizer.GetQueryVariants("BlackedRaw").Should().Contain("blacked raw");
        }

        [Test]
        public void should_remove_spaces_into_variant()
        {
            SiteSearchNormalizer.GetQueryVariants("blacked raw").Should().Contain("blackedraw");
        }

        [Test]
        public void should_keep_original_first_and_limit_variants()
        {
            var variants = SiteSearchNormalizer.GetQueryVariants("www.Brazzers-Exxtra.com");

            variants.First().Should().Be("www.brazzers-exxtra.com");
            variants.Should().OnlyHaveUniqueItems();
            variants.Count.Should().BeLessOrEqualTo(4);
            variants.Should().Contain("brazzers exxtra");
        }

        [Test]
        public void comparer_should_prefer_compact_match_over_partial()
        {
            var series = new List<Series>
            {
                new Series { Title = "Blacked" },
                new Series { Title = "Blacked Raw" },
                new Series { Title = "Raw Attack" }
            };

            series.OrderBy(s => s, new SearchSeriesComparer("BlackedRaw")).First().Title.Should().Be("Blacked Raw");
        }

        [Test]
        public void comparer_should_prefer_prefix_match_over_contains()
        {
            var series = new List<Series>
            {
                new Series { Title = "Real Wife Stories Brazzers" },
                new Series { Title = "Brazzers Exxtra" }
            };

            series.OrderBy(s => s, new SearchSeriesComparer("brazzers")).First().Title.Should().Be("Brazzers Exxtra");
        }

        [Test]
        public void should_parse_tpdb_site_page()
        {
            var json = @"{
                ""data"": [
                    { ""id"": 12, ""uuid"": ""abc"", ""name"": ""Blacked Raw"", ""short_name"": ""blackedraw"", ""url"": ""https://www.blackedraw.com"", ""logo"": ""https://img/logo.png"", ""network"": { ""id"": 3, ""name"": ""Vixen Media Group"" } },
                    { ""id"": null, ""name"": ""broken"" },
                    { ""id"": 13, ""name"": ""Tushy"" }
                ],
                ""meta"": { ""current_page"": 2, ""last_page"": 40, ""per_page"": 2, ""total"": 80 }
            }";

            Mocker.GetMock<IConfigService>().SetupGet(c => c.TpdbApiKey).Returns("key");
            Mocker.GetMock<IHttpClient>().Setup(c => c.Get(It.IsAny<HttpRequest>())).Returns<HttpRequest>(r => new HttpResponse(r, new HttpHeader(), json));
            Mocker.SetConstant<ITpdbApiClient>(Mocker.Resolve<TpdbApiClient>());

            var page = Mocker.Resolve<TpdbSiteBrowser>().FetchListPage(1, 50);

            page.Page.Should().Be(2);
            page.TotalPages.Should().Be(40);
            page.TotalRecords.Should().Be(80);
            page.Records.Should().HaveCount(2);
            page.Records[0].TpdbId.Should().Be(12);
            page.Records[0].Network.Should().Be("Vixen Media Group");
            page.Records[1].Network.Should().BeNull();
        }
    }
}

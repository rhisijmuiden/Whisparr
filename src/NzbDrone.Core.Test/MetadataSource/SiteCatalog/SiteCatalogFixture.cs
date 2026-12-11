using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MetadataSource.SiteCatalog;
using NzbDrone.Core.MetadataSource.SkyHook;
using NzbDrone.Core.MetadataSource.SkyHook.Resource;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MetadataSource.SiteCatalog
{
    [TestFixture]
    public class SiteCatalogFixture : CoreTest
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

        private static SiteCatalogEntry Site(int id, string title, string network = null, string country = null, DateTime? lastRelease = null, bool checkedDetails = true, bool metadataEnded = false, params string[] categories)
        {
            return new SiteCatalogEntry
            {
                TpdbId = id,
                Title = title,
                Network = network,
                Country = country,
                Categories = categories.ToList(),
                LastRelease = lastRelease,
                SceneCount = lastRelease.HasValue ? 10 : 0,
                MetadataEnded = metadataEnded,
                DetailsUpdatedAt = checkedDetails ? Now : null,
                ListedAt = Now
            };
        }

        private List<SiteCatalogEntry> Catalog()
        {
            return new List<SiteCatalogEntry>
            {
                Site(1, "Vixen", "Vixen Media", "US", Now.AddDays(-3), categories: new[] { "Straight" }),
                Site(2, "Old Site", "Vixen Media", "US", Now.AddYears(-3), categories: new[] { "Straight" }),
                Site(3, "Dutch Site", null, "NL", Now.AddMonths(-2), categories: new[] { "Amateur" }),
                Site(4, "Never Checked", null, null, null, checkedDetails: false),
                Site(5, "Closed By Metadata", null, "DE", Now.AddDays(-1), metadataEnded: true),
                Site(6, "Quiet Site", null, "CZ", Now.AddMonths(-8))
            };
        }

        private SiteBrowsePageResult Run(SiteBrowseFilter filter, HashSet<int> library = null)
        {
            var page = SiteCatalogService.Filter(Catalog(), filter, library ?? new HashSet<int>(), Now);
            return new SiteBrowsePageResult(page.Records.Select(r => r.TpdbId).ToList(), page);
        }

        private record SiteBrowsePageResult(List<int> Ids, NzbDrone.Core.MetadataSource.Tpdb.SiteBrowsePage Page);

        [Test]
        public void should_mark_status_from_newest_scene()
        {
            var months6 = Run(new SiteBrowseFilter { Status = "ended", EndedAfterMonths = 6 });
            months6.Ids.Should().BeEquivalentTo(new[] { 2, 5, 6 });

            var months12 = Run(new SiteBrowseFilter { Status = "ended", EndedAfterMonths = 12 });
            months12.Ids.Should().BeEquivalentTo(new[] { 2, 5 });

            Run(new SiteBrowseFilter { Status = "active" }).Ids.Should().BeEquivalentTo(new[] { 1, 3 });
            Run(new SiteBrowseFilter { Status = "unknown" }).Ids.Should().BeEquivalentTo(new[] { 4 });
        }

        [Test]
        public void should_give_reason_for_ended()
        {
            var page = Run(new SiteBrowseFilter { Status = "ended" }).Page;

            page.Records.Single(r => r.TpdbId == 5).StatusReason.Should().Be("metadata");
            page.Records.Single(r => r.TpdbId == 2).StatusReason.Should().Be("noNewScenes");
        }

        [Test]
        public void should_filter_on_network_country_and_category()
        {
            Run(new SiteBrowseFilter { Network = "vixen media" }).Ids.Should().BeEquivalentTo(new[] { 1, 2 });
            Run(new SiteBrowseFilter { Country = "NL" }).Ids.Should().BeEquivalentTo(new[] { 3 });
            Run(new SiteBrowseFilter { Country = "none" }).Ids.Should().BeEquivalentTo(new[] { 4 });
            Run(new SiteBrowseFilter { Category = "amateur" }).Ids.Should().BeEquivalentTo(new[] { 3 });
            Run(new SiteBrowseFilter { Network = "Vixen Media", Status = "active" }).Ids.Should().BeEquivalentTo(new[] { 1 });
        }

        [Test]
        public void should_search_and_hide_library_sites()
        {
            Run(new SiteBrowseFilter { Term = "old" }).Ids.Should().BeEquivalentTo(new[] { 2 });
            Run(new SiteBrowseFilter { Term = "vixen" }).Ids.Should().BeEquivalentTo(new[] { 1, 2 });
            Run(new SiteBrowseFilter { HideInLibrary = true }, new HashSet<int> { 1, 2, 3 }).Ids.Should().BeEquivalentTo(new[] { 4, 5, 6 });
        }

        [Test]
        public void should_count_facets_before_dropdown_filters()
        {
            var page = Run(new SiteBrowseFilter { Country = "NL" }).Page;

            page.Facets.Countries.Should().Contain(f => f.Value == "US" && f.Count == 2);
            page.Facets.Networks.Should().ContainSingle(f => f.Value == "Vixen Media" && f.Count == 2);
            page.Facets.Statuses.Sum(f => f.Count).Should().Be(6);
        }

        [Test]
        public void should_sort_and_page()
        {
            var latest = Run(new SiteBrowseFilter { Sort = "latest", PageSize = 2, Page = 1 });
            latest.Ids.Should().Equal(5, 1);
            latest.Page.TotalPages.Should().Be(3);
            latest.Page.TotalRecords.Should().Be(6);

            Run(new SiteBrowseFilter { Sort = "latest", PageSize = 2, Page = 3 }).Ids.Should().Equal(2, 4);
        }

        [Test]
        public void should_filter_on_language()
        {
            var entries = new List<SiteCatalogEntry>
            {
                new SiteCatalogEntry { TpdbId = 1, Title = "A", Language = "ces", Categories = new List<string>() },
                new SiteCatalogEntry { TpdbId = 2, Title = "B", Language = "cs", Categories = new List<string>() },
                new SiteCatalogEntry { TpdbId = 3, Title = "C", Language = "EN", Categories = new List<string>() },
                new SiteCatalogEntry { TpdbId = 4, Title = "D", Categories = new List<string>() }
            };

            var page = SiteCatalogService.Filter(entries, new SiteBrowseFilter { Language = "cs" }, new HashSet<int>(), Now);
            page.Records.Select(r => r.TpdbId).Should().BeEquivalentTo(new[] { 1, 2 });
            page.Facets.Languages.Should().Contain(f => f.Value == "cs" && f.Count == 2);

            SiteCatalogService.Filter(entries, new SiteBrowseFilter { Language = "none" }, new HashSet<int>(), Now)
                .Records.Select(r => r.TpdbId).Should().BeEquivalentTo(new[] { 4 });
        }

        [TestCase("https://www.example.de", "DE")]
        [TestCase("example.co.uk", "GB")]
        [TestCase("https://site.com.br/videos", "BR")]
        [TestCase("https://www.example.nl/", "NL")]
        [TestCase("https://www.example.com", null)]
        [TestCase("https://example.co", null)]
        [TestCase("https://example.xxx", null)]
        [TestCase("", null)]
        public void should_get_country_from_domain(string url, string expected)
        {
            SiteCountryResolver.FromUrl(url).Should().Be(expected);
        }

        [Test]
        public void should_prefer_metadata_then_domain_then_language()
        {
            SiteCountryResolver.Resolve("fr", "https://example.de", "ja").Should().Be("FR");
            SiteCountryResolver.Resolve(null, "https://example.de", "ja").Should().Be("DE");
            SiteCountryResolver.Resolve(null, "https://example.com", "ja").Should().Be("JP");
            SiteCountryResolver.Resolve(null, "https://example.com", "en").Should().BeNull();
        }

        [Test]
        public void should_map_site_summary_into_entry()
        {
            var show = new ShowResource
            {
                ForeignId = 42,
                Status = "Ended",
                OriginalLanguage = "cs",
                Genres = new List<string> { "Amateur", "amateur", "Couples" },
                Types = new List<string> { "JAV" },
                Episodes = new List<EpisodeResource>
                {
                    new EpisodeResource { ReleaseDate = "2019-05-01" },
                    new EpisodeResource { ReleaseDate = "2021-02-03" },
                    new EpisodeResource { ReleaseDate = null }
                }
            };

            var summary = SkyHookProxy.MapSiteSummary(show);
            summary.SceneCount.Should().Be(3);
            summary.FirstRelease.Should().Be(new DateTime(2019, 5, 1, 0, 0, 0, DateTimeKind.Utc));
            summary.LastRelease.Should().Be(new DateTime(2021, 2, 3, 0, 0, 0, DateTimeKind.Utc));

            var entry = new SiteCatalogEntry { TpdbId = 42, Title = "x", Url = "https://example.com" };
            SiteCatalogService.ApplySummary(entry, summary);

            entry.MetadataEnded.Should().BeTrue();
            entry.Country.Should().Be("CZ");
            entry.Categories.Should().Equal("Amateur", "Couples", "JAV");
            SiteActivity.GetStatus(entry, 6, Now).Should().Be(SiteActivityStatus.Ended);
        }
    }
}

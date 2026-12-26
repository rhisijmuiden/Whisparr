using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.MetadataSource.Tpdb
{
    [TestFixture]
    public class TpdbSiteSourceFixture : CoreTest<TpdbSiteSource>
    {
        private const int SiteId = 94;

        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<ITpdbApiClient>()
                  .Setup(c => c.GetItem("sites", SiteId.ToString()))
                  .Returns(JObject.Parse(@"{""uuid"":""u"",""id"":94,""name"":""Example Site"",""short_name"":""examplesite"",""description"":""About"",
                      ""logo"":""https://cdn.example/logo.png"",""poster"":""https://cdn.example/poster.jpg"",""network"":{""id"":1,""name"":""Example Network""}}"));

            GivenPages("jav", 0, new List<JObject>());
        }

        private static JObject Scene(int id, string date = "2024-05-06", int siteId = SiteId)
        {
            return new JObject
            {
                ["id"] = "00000000-0000-0000-0000-" + id.ToString("D12"),
                ["_id"] = id,
                ["title"] = "Scene " + id,
                ["date"] = date,
                ["site"] = new JObject { ["uuid"] = "u", ["id"] = siteId, ["name"] = "Site" }
            };
        }

        private void GivenPages(string resource, int total, params List<JObject>[] pages)
        {
            Mocker.GetMock<ITpdbApiClient>()
                  .Setup(c => c.GetPage(resource, It.IsAny<IDictionary<string, string>>(), It.IsAny<int>(), It.IsAny<int>()))
                  .Returns<string, IDictionary<string, string>, int, int>((_, _, page, perPage) => new TpdbPage
                  {
                      Data = pages[page - 1],
                      CurrentPage = page,
                      LastPage = pages.Length,
                      PerPage = perPage,
                      Total = total
                  });
        }

        private void VerifyPagesAsked(string resource, int count)
        {
            Mocker.GetMock<ITpdbApiClient>().Verify(c => c.GetPage(resource, It.IsAny<IDictionary<string, string>>(), It.IsAny<int>(), It.IsAny<int>()), Times.Exactly(count));
        }

        private void GivenLibrary(int scenes, Series series = null)
        {
            series ??= new Series();
            series.Id = 5;
            series.TvdbId = SiteId;

            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByTvdbId(SiteId)).Returns(series);
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(5)).Returns(Enumerable.Range(1, scenes).Select(i => new Episode { TvdbId = i }).ToList());
        }

        [Test]
        public void should_read_all_pages()
        {
            GivenPages("scenes", 3, new List<JObject> { Scene(1), Scene(2, "2023-01-01") }, new List<JObject> { Scene(3, "2022-01-01") });

            var show = Subject.GetSite(SiteId);

            show.ForeignId.Should().Be(SiteId);
            show.Title.Should().Be("Example Site");
            show.Network.Should().Be("Example Network");
            show.Slug.Should().Be("example-site");
            show.FirstAired.Should().Be("2022-01-01");
            show.Images.Select(i => i.CoverType).Should().BeEquivalentTo("poster", "logo");
            show.Episodes.Select(e => e.ForeignId).Should().BeEquivalentTo(new[] { 1, 2, 3 });
            show.Years.Should().Equal(2022, 2023, 2024);
            Mocker.GetMock<ITpdbApiClient>().Verify(c => c.GetPage("scenes", It.Is<IDictionary<string, string>>(q => q[TpdbSiteSource.SiteFilterParameter] == "94"), 1, TpdbListReader.PageSize), Times.Once());
        }

        [Test]
        public void should_throw_when_there_are_fewer_scenes_than_the_total()
        {
            GivenPages("scenes", 4, new List<JObject> { Scene(1), Scene(2) }, new List<JObject> { Scene(3) });

            Assert.Throws<TpdbInvalidAnswerException>(() => Subject.GetSite(SiteId)).Message.Should().Contain("3 of the 4");
        }

        [Test]
        public void should_not_count_a_scene_twice()
        {
            GivenPages("scenes", 3, new List<JObject> { Scene(1), Scene(2) }, new List<JObject> { Scene(2) });

            Assert.Throws<TpdbInvalidAnswerException>(() => Subject.GetSite(SiteId));
        }

        [Test]
        public void should_find_a_scene_that_fell_between_two_pages_in_another_order()
        {
            GivenPages("scenes", 3, new List<JObject> { Scene(1), Scene(2) }, new List<JObject> { Scene(2) });
            Mocker.GetMock<ITpdbApiClient>()
                  .Setup(c => c.GetPage("scenes", It.Is<IDictionary<string, string>>(q => q[TpdbListReader.OrderParameter] == TpdbListReader.NewestAddedFirst && q[TpdbSiteSource.SiteFilterParameter] == "94"), 1, TpdbListReader.SecondTryPageSize))
                  .Returns(new TpdbPage { Data = new List<JObject> { Scene(3), Scene(2), Scene(1) }, LastPage = 1, Total = 3 });

            Subject.GetSite(SiteId).Episodes.Select(e => e.ForeignId).Should().BeEquivalentTo(new[] { 1, 2, 3 });
        }

        [Test]
        public void should_ask_for_a_fixed_order()
        {
            GivenPages("scenes", 1, new List<JObject> { Scene(1) });

            Subject.GetSite(SiteId);

            Mocker.GetMock<ITpdbApiClient>().Verify(c => c.GetPage("scenes", It.Is<IDictionary<string, string>>(q => q["orderBy"] == "recently_released"), 1, 25), Times.Once());
        }

        [Test]
        public void should_throw_when_the_total_is_at_the_limit_of_theporndb()
        {
            GivenPages("scenes", TpdbListReader.MaxTotal, new List<JObject> { Scene(1) });

            Assert.Throws<TpdbInvalidAnswerException>(() => Subject.GetSite(SiteId)).Message.Should().Contain("at most");
            VerifyPagesAsked("scenes", 1);
        }

        [Test]
        public void should_throw_when_a_page_fails()
        {
            GivenPages("scenes", 3, new List<JObject> { Scene(1), Scene(2) }, new List<JObject> { Scene(3) });
            Mocker.GetMock<ITpdbApiClient>()
                  .Setup(c => c.GetPage("scenes", It.IsAny<IDictionary<string, string>>(), 2, It.IsAny<int>()))
                  .Throws(new TimeoutException());

            Assert.Throws<TimeoutException>(() => Subject.GetSite(SiteId));
        }

        [Test]
        public void should_stop_when_every_page_is_the_same()
        {
            var client = new Mock<ITpdbApiClient>();
            client.Setup(c => c.GetPage("scenes", It.IsAny<IDictionary<string, string>>(), It.IsAny<int>(), It.IsAny<int>()))
                  .Returns(() => new TpdbPage { Data = new List<JObject> { new JObject { ["_id"] = 1 } }, LastPage = 5000, Total = 5000, HasTotal = true });

            Assert.Throws<TpdbInvalidAnswerException>(() => client.Object.GetAll("scenes", new Dictionary<string, string>()));

            client.Verify(c => c.GetPage("scenes", It.IsAny<IDictionary<string, string>>(), It.IsAny<int>(), It.IsAny<int>()), Times.Exactly(4));
        }

        [Test]
        public void should_throw_when_the_total_is_unknown()
        {
            Mocker.GetMock<ITpdbApiClient>()
                  .Setup(c => c.GetPage("scenes", It.IsAny<IDictionary<string, string>>(), 1, It.IsAny<int>()))
                  .Returns(new TpdbPage { Data = new List<JObject> { Scene(1) }, LastPage = 1, Total = 1, HasTotal = false });

            Assert.Throws<TpdbInvalidAnswerException>(() => Subject.GetSite(SiteId));
        }

        [Test]
        public void should_throw_on_a_scene_without_a_number()
        {
            GivenPages("scenes", 1, new List<JObject> { new JObject { ["id"] = "uuid", ["site_id"] = SiteId } });

            Assert.Throws<TpdbInvalidAnswerException>(() => Subject.GetSite(SiteId));
        }

        [Test]
        public void should_stop_after_the_first_page_with_scenes_of_other_sites()
        {
            GivenPages("scenes", 500000, new List<JObject> { Scene(1), Scene(2, siteId: 7) }, new List<JObject> { Scene(3) });

            Assert.Throws<TpdbInvalidAnswerException>(() => Subject.GetSite(SiteId)).Message.Should().Contain("other sites");
            VerifyPagesAsked("scenes", 1);
        }

        [Test]
        public void should_not_trust_a_scene_without_a_site()
        {
            GivenPages("scenes", 1, new List<JObject> { new JObject { ["_id"] = 1 } });

            Assert.Throws<TpdbInvalidAnswerException>(() => Subject.GetSite(SiteId));
        }

        [Test]
        public void should_accept_site_id_instead_of_site()
        {
            GivenPages("scenes", 1, new List<JObject> { new JObject { ["_id"] = 1, ["site_id"] = SiteId } });

            Subject.GetSite(SiteId).Episodes.Should().ContainSingle();
        }

        [Test]
        public void should_use_jav_when_the_site_has_no_scenes()
        {
            GivenPages("scenes", 0, new List<JObject>());
            GivenPages("jav", 1, new List<JObject> { Scene(1) });

            var show = Subject.GetSite(SiteId);

            show.Episodes.Should().ContainSingle();
            show.Types.Should().Equal("JAV");
        }

        [Test]
        public void should_allow_a_new_site_without_scenes()
        {
            GivenPages("scenes", 0, new List<JObject>());

            Subject.GetSite(SiteId).Episodes.Should().BeEmpty();
        }

        [TestCase(1, 0)]
        [TestCase(500, 0)]
        [TestCase(5, 2)]
        public void should_protect_scenes_in_the_library(int inLibrary, int remote)
        {
            GivenLibrary(inLibrary);
            GivenPages("scenes", remote, Enumerable.Range(1, remote).Select(i => Scene(i)).ToList());

            Assert.Throws<TpdbInvalidAnswerException>(() => Subject.GetSite(SiteId)).Message.Should().Contain("Nothing was changed");
        }

        [Test]
        public void should_allow_a_few_removed_scenes()
        {
            GivenLibrary(4);
            GivenPages("scenes", 3, new List<JObject> { Scene(1), Scene(2), Scene(3) });

            Subject.GetSite(SiteId).Episodes.Should().HaveCount(3);
        }

        [Test]
        public void should_not_count_movies_as_scenes_of_the_library()
        {
            GivenLibrary(1);
            var rows = Enumerable.Range(1, 9).Select(i => new Episode { TvdbId = i, ItemType = EpisodeItemType.Movie }).Append(new Episode { TvdbId = 1 }).ToList();
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(5)).Returns(rows);
            GivenPages("scenes", 1, new List<JObject> { Scene(1) });

            Subject.GetSite(SiteId).Episodes.Should().ContainSingle();
        }

        [Test]
        public void should_keep_details_that_theporndb_does_not_have()
        {
            GivenLibrary(1, new Series { TitleSlug = "old-slug", Genres = new List<string> { "Amateur" }, OriginalLanguage = Language.Czech, Status = SeriesStatusType.Ended });
            GivenPages("scenes", 1, new List<JObject> { Scene(1) });

            var show = Subject.GetSite(SiteId);

            show.Slug.Should().Be("old-slug");
            show.Genres.Should().Equal("Amateur");
            show.OriginalLanguage.Should().Be("ces");
            show.Status.Should().Be("ended");
        }

        [Test]
        public void should_make_slug_unique()
        {
            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByTitleSlug("example-site")).Returns(new Series { TvdbId = 1 });
            GivenPages("scenes", 1, new List<JObject> { Scene(1) });

            Subject.GetSite(SiteId).Slug.Should().Be("example-site-94");
        }

        [Test]
        public void should_throw_series_not_found()
        {
            Mocker.GetMock<ITpdbApiClient>().Setup(c => c.GetItem("sites", "94")).Throws(new TpdbNotFoundException("sites", "94"));

            Assert.Throws<SeriesNotFoundException>(() => Subject.GetSite(SiteId));
        }

        [Test]
        public void should_throw_when_another_site_is_sent()
        {
            Mocker.GetMock<ITpdbApiClient>().Setup(c => c.GetItem("sites", "94")).Returns(JObject.Parse(@"{""id"":95,""name"":""Other""}"));

            Assert.Throws<TpdbInvalidAnswerException>(() => Subject.GetSite(SiteId));
        }

        [Test]
        public void should_summarize_with_first_and_last_page_only()
        {
            GivenPages("scenes", 51, new List<JObject> { Scene(1, "2024-05-06"), Scene(2, "2024-05-01") }, new List<JObject> { Scene(3, "2023-01-01") }, new List<JObject> { Scene(4, "2020-01-02") });

            var summary = Subject.GetSummary(SiteId);

            summary.SceneCount.Should().Be(51);
            summary.LastRelease.Should().Be(new DateTime(2024, 5, 6));
            summary.FirstRelease.Should().Be(new DateTime(2020, 1, 2));
            VerifyPagesAsked("scenes", 2);
        }

        [Test]
        public void should_not_guess_dates_when_the_list_is_not_sorted()
        {
            GivenPages("scenes", 26, new List<JObject> { Scene(1, "2019-05-06"), Scene(2, "2024-05-01") }, new List<JObject> { Scene(3, "2023-01-01") });

            var summary = Subject.GetSummary(SiteId);

            summary.LastRelease.Should().BeNull();
            summary.FirstRelease.Should().BeNull();
        }

        [Test]
        public void should_search_sites()
        {
            GivenPages("sites", 2, new List<JObject> { JObject.Parse(@"{""id"":3,""name"":""Found""}"), JObject.Parse(@"{""id"":null,""name"":""No id""}") });

            var result = Subject.Search("found");

            result.Should().ContainSingle();
            result[0].Slug.Should().Be("found");
        }
    }
}

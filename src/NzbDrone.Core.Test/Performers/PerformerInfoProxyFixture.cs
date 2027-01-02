using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Core.ImportLists;
using NzbDrone.Core.ImportLists.TPDb;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Performers;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Performers
{
    [TestFixture]
    public class PerformerInfoProxyFixture : CoreTest<PerformerInfoProxy>
    {
        private Series _jane;
        private ImportListDefinition _follow;

        [SetUp]
        public void Setup()
        {
            _jane = new Series { Id = 1, TvdbId = -1, PerformerId = "jane-id", Title = "Jane Doe", TitleSlug = "performer-jane-doe" };
            _follow = new ImportListDefinition { Id = 3, Settings = new TPDbPerformerSettings { PerformerId = "JANE-ID" } };

            Mocker.GetMock<IImportListFactory>().Setup(f => f.All()).Returns(new List<ImportListDefinition> { _follow });
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(1)).Returns(new List<Episode>());
            Mocker.GetMock<ITpdbApiClient>().Setup(c => c.GetItem("performers", "jane-id")).Returns(JObject.Parse(@"{""bio"":""Hello"",""image"":""https://cdn.example/jane.jpg""}"));
        }

        private void GivenScenes(params string[] scenes)
        {
            Mocker.GetMock<ITpdbApiClient>()
                  .Setup(c => c.GetPage("performers/jane-id/scenes", It.IsAny<IDictionary<string, string>>(), It.IsAny<int>(), It.IsAny<int>()))
                  .Returns(new TpdbPage { Data = scenes.Select(JObject.Parse).ToList(), Total = scenes.Length, HasTotal = true, LastPage = 1, CurrentPage = 1 });
        }

        [Test]
        public void should_give_scenes_of_all_sites_with_their_site()
        {
            GivenScenes(@"{""_id"":11,""title"":""Summer Rain"",""date"":""2024-05-01"",""site"":{""id"":7,""name"":""Blue Site""}}",
                        @"{""_id"":12,""title"":""Winter Snow"",""date"":""2023-01-02"",""site"":{""id"":8,""name"":""Red Site""}}");

            var info = Subject.GetPerformerInfo(_jane);

            info.Item1.Title.Should().Be("Jane Doe");
            info.Item1.TvdbId.Should().Be(-1);
            info.Item1.Overview.Should().Be("Hello");
            info.Item1.Seasons.Select(s => s.SeasonNumber).Should().Equal(2023, 2024);
            info.Item2.Select(e => e.SiteTitle).Should().Equal("Blue Site", "Red Site");
            info.Item2.Select(e => e.SiteId).Should().Equal(7, 8);
            info.Item2.Select(e => e.TvdbId).Should().Equal(11, 12);
        }

        [Test]
        public void should_leave_out_excluded_sites()
        {
            ((TPDbPerformerSettings)_follow.Settings).ExcludedSiteIds = new[] { 8 };

            GivenScenes(@"{""_id"":11,""title"":""Summer Rain"",""date"":""2024-05-01"",""site"":{""id"":7,""name"":""Blue Site""}}",
                        @"{""_id"":12,""title"":""Winter Snow"",""date"":""2023-01-02"",""site"":{""id"":8,""name"":""Red Site""}}");

            Subject.GetPerformerInfo(_jane).Item2.Select(e => e.TvdbId).Should().Equal(11);
        }

        [Test]
        public void should_refuse_an_answer_that_would_empty_the_folder()
        {
            GivenScenes();
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(1)).Returns(new List<Episode> { new Episode { Id = 1 } });

            Assert.Throws<TpdbInvalidAnswerException>(() => Subject.GetPerformerInfo(_jane));
            Mocker.GetMock<IImportListStatusService>().Verify(s => s.RecordFailure(3, It.IsAny<TimeSpan>()), Times.Once());
        }

        [Test]
        public void should_work_without_the_details_of_the_performer()
        {
            GivenScenes(@"{""_id"":11,""title"":""Summer Rain"",""date"":""2024-05-01"",""site"":{""id"":7,""name"":""Blue Site""}}");
            Mocker.GetMock<ITpdbApiClient>().Setup(c => c.GetItem("performers", "jane-id")).Throws(new Exception("down"));

            Subject.GetPerformerInfo(_jane).Item2.Should().HaveCount(1);
            ExceptionVerification.ExpectedWarns(1);
        }
    }
}

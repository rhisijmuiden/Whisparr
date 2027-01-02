using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Performers;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.Performers
{
    [TestFixture]
    public class PerformerSceneServiceFixture : DbTest<PerformerSceneService, Episode>
    {
        private Series _site;
        private Series _jane;
        private Series _mary;

        [SetUp]
        public void Setup()
        {
            Mocker.SetConstant<IEpisodeRepository>(Mocker.Resolve<EpisodeRepository>());
            Mocker.SetConstant<ISeriesRepository>(Mocker.Resolve<SeriesRepository>());

            _site = AddSeries(7, "Blue Site", null);
            _jane = AddSeries(-1, "Jane Doe", "jane-id");
            _mary = AddSeries(-2, "Mary Major", "mary-id");
        }

        private Series AddSeries(int tvdbId, string title, string performerId)
        {
            return Db.Insert(new Series
            {
                TvdbId = tvdbId,
                Title = title,
                CleanTitle = title.ToLower().Replace(" ", ""),
                SortTitle = title,
                TitleSlug = title,
                Path = "/media/" + title,
                PerformerId = performerId,
                Monitored = true,
                QualityProfileId = 1,
                Ratings = new Ratings()
            });
        }

        private Episode AddScene(Series series, int tvdbId = 100, int fileId = 0, bool monitored = true)
        {
            return Db.Insert(new Episode
            {
                SeriesId = series.Id,
                TvdbId = tvdbId,
                SiteId = series.IsPerformer ? 7 : 0,
                SiteTitle = series.IsPerformer ? "Blue Site" : null,
                Title = "Summer Rain",
                AirDate = "2024-05-01",
                SeasonNumber = 2024,
                EpisodeFileId = fileId,
                Monitored = monitored,
                Actors = new List<Actor> { new Actor { Name = "Jane Doe", Gender = Gender.Female } },
                Ratings = new Ratings()
            });
        }

        private List<int> Monitored()
        {
            return Db.All<Episode>().Where(e => e.Monitored).Select(e => e.Id).ToList();
        }

        [Test]
        public void should_want_a_scene_in_the_folder_of_the_performer_only()
        {
            AddScene(_site);
            var owner = AddScene(_jane);
            AddScene(_mary);
            var other = AddScene(_site, 101);

            Subject.SettleDoubles(_site.Id);

            Monitored().Should().BeEquivalentTo(new[] { owner.Id, other.Id });
        }

        [Test]
        public void should_not_want_a_scene_that_the_site_has_already()
        {
            var site = AddScene(_site, fileId: 5);
            AddScene(_jane);

            Subject.SettleDoubles(_jane.Id);

            Monitored().Should().BeEquivalentTo(new[] { site.Id });
        }

        [Test]
        public void should_leave_the_site_alone_when_the_performer_is_not_wanted()
        {
            _jane.Monitored = false;
            Db.Update(_jane);

            var site = AddScene(_site);
            AddScene(_jane);

            Subject.SettleDoubles(_jane.Id);

            Monitored().Should().Contain(site.Id);
            Subject.FindInPerformerFolder(site).Should().BeNull();
        }

        [Test]
        public void should_find_the_folder_for_a_release()
        {
            var site = AddScene(_site);
            var scene = AddScene(_jane);
            var info = Parser.Parser.ParseTitle("BlueSite.24.05.01.Jane.Doe.Summer.Rain.XXX.1080p.MP4-GRP");

            Subject.FindPerformer(info, true).Id.Should().Be(_jane.Id);
            Subject.FindInPerformerFolder(site).Id.Should().Be(scene.Id);
        }

        [Test]
        public void should_only_find_an_unwanted_scene_when_asked()
        {
            AddScene(_jane, monitored: false);
            var info = Parser.Parser.ParseTitle("BlueSite.24.05.01.Jane.Doe.Summer.Rain.XXX.1080p.MP4-GRP");

            Subject.FindPerformer(info, true).Should().BeNull();
            Subject.FindPerformer(info, false).Id.Should().Be(_jane.Id);
        }

        [Test]
        public void should_prefer_the_site_when_a_performer_has_the_same_name()
        {
            var site = AddSeries(8, "Jane Doe", null);

            Mocker.Resolve<SeriesRepository>().FindByTitle("janedoe").Id.Should().Be(site.Id);
            Mocker.Resolve<SeriesRepository>().FindByPerformerId("jane-id").Id.Should().Be(_jane.Id);
        }
    }
}

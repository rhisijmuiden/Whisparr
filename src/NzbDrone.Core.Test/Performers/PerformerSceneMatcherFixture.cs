using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Performers;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.Performers
{
    [TestFixture]
    public class PerformerSceneMatcherFixture
    {
        private static Episode Scene(int id, string site, string title, params string[] women)
        {
            var scene = new Episode { Id = id, TvdbId = 100 + id, SiteId = 7, SiteTitle = site, Title = title, AirDate = "2024-05-01" };

            foreach (var name in women)
            {
                scene.Actors.Add(new Actor { Name = name, Gender = Gender.Female });
            }

            scene.Actors.Add(new Actor { Name = "John Smith", Gender = Gender.Male });

            return scene;
        }

        private static Episode Find(string release, bool requireSite, params Episode[] scenes)
        {
            return PerformerSceneMatcher.Find(scenes, Parser.Parser.ParseTitle(release), requireSite);
        }

        [TestCase("Blue.Site.24.05.01.Jane.Doe.Summer.Rain.XXX.1080p.MP4-GRP")]
        [TestCase("BlueSite.24.05.01.Jane.Doe.XXX.1080p.MP4-GRP")]
        [TestCase("BlueSite.24.05.01.Summer.Rain.XXX.1080p.MP4-GRP")]
        public void should_find_scene_by_site_date_and_performer_or_title(string release)
        {
            Find(release, true, Scene(1, "Blue Site", "Summer Rain", "Jane Doe")).Id.Should().Be(1);
        }

        [TestCase("BlueSite.24.05.01.Mary.Major.Winter.Snow.XXX.1080p.MP4-GRP", Description = "other scene of the site on that day")]
        [TestCase("BlueSite.24.05.01.John.Smith.And.Mary.Major.XXX.1080p.MP4-GRP", Description = "only the man is the same")]
        [TestCase("RedSite.24.05.01.Jane.Doe.Summer.Rain.XXX.1080p.MP4-GRP", Description = "other site")]
        [TestCase("BlueSite.24.05.02.Jane.Doe.Summer.Rain.XXX.1080p.MP4-GRP", Description = "other day")]
        public void should_not_find_another_scene(string release)
        {
            Find(release, true, Scene(1, "Blue Site", "Summer Rain", "Jane Doe")).Should().BeNull();
        }

        [Test]
        public void should_not_take_the_name_of_the_site_for_the_performer()
        {
            Find("JaneDoe.24.05.01.Mary.Major.XXX.1080p.MP4-GRP", true, Scene(1, "Jane Doe", "Summer Rain", "Jane Doe")).Should().BeNull();
        }

        [Test]
        public void should_use_the_title_when_performer_has_two_scenes_on_one_day()
        {
            var scenes = new[] { Scene(1, "Blue Site", "Summer Rain", "Jane Doe"), Scene(2, "Blue Site", "Winter Snow", "Jane Doe") };

            Find("BlueSite.24.05.01.Jane.Doe.Winter.Snow.XXX.1080p.MP4-GRP", true, scenes).Id.Should().Be(2);
            Find("BlueSite.24.05.01.Jane.Doe.XXX.1080p.MP4-GRP", true, scenes).Should().BeNull();
        }

        [Test]
        public void should_find_by_title_without_the_site_when_the_folder_is_known()
        {
            Find("Other.Name.24.05.01.Summer.Rain.XXX.1080p.MP4-GRP", false, Scene(1, "Blue Site", "Summer Rain", "Jane Doe")).Id.Should().Be(1);
        }

        [Test]
        public void should_keep_one_row_per_scene()
        {
            var site = new Episode { Id = 1, SeriesId = 1, TvdbId = 5, Monitored = true };
            var performer = new Episode { Id = 2, SeriesId = 2, TvdbId = 5, SiteId = 7, Monitored = true };
            var other = new Episode { Id = 3, SeriesId = 1, TvdbId = 6 };

            new List<Episode> { site, performer, other }.WithoutDoubles().Should().BeEquivalentTo(new[] { performer, other });

            site.EpisodeFileId = 9;
            new List<Episode> { site, performer, other }.WithoutDoubles().Should().BeEquivalentTo(new[] { site, other });
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.ParserTests
{
    [TestFixture]
    public class SceneTitleMatcherFixture : CoreTest
    {
        private List<Episode> _episodes;

        [SetUp]
        public void Setup()
        {
            _episodes = new List<Episode>
            {
                new Episode { Id = 1, SeasonNumber = 2019, Title = "Summer Heat Wave", Actors = new List<Actor> { new Actor { Name = "Jane Doe" } } },
                new Episode { Id = 2, SeasonNumber = 2021, Title = "Summer Heat Wave Part 2", Actors = new List<Actor> { new Actor { Name = "Ann Smith" } } },
                new Episode { Id = 3, SeasonNumber = 2023, Title = "Don't Stop Me Now", Actors = new List<Actor>() },
                new Episode { Id = 4, SeasonNumber = 2020, Title = "Hot", Actors = new List<Actor>() },
                new Episode { Id = 5, SeasonNumber = 2018, Title = "Double Trouble", Actors = new List<Actor> { new Actor { Name = "Mia Rose" } } },
                new Episode { Id = 6, SeasonNumber = 2022, Title = "Double Trouble", Actors = new List<Actor> { new Actor { Name = "Lily Gray" } } }
            };
        }

        [TestCase("BlackedRaw - Summer Heat Wave - 1080p", 1)]
        [TestCase("blackedraw.summer.heat.wave.part.2.1080p", 2)]
        [TestCase("BlackedRaw Dont Stop Me Now [2160p]", 3)]
        [TestCase("BlackedRaw.Double.Trouble.Lily.Gray.XXX", 6)]
        public void should_match_scene_by_title_across_years(string fileName, int expectedId)
        {
            SceneTitleMatcher.FindBestMatch(_episodes, fileName).Id.Should().Be(expectedId);
        }

        [TestCase("BlackedRaw.Hot.Stuff.1080p")]
        [TestCase("BlackedRaw.Double.Trouble.1080p")]
        [TestCase("BlackedRaw.Something.Else.Entirely")]
        [TestCase("")]
        public void should_not_match_short_ambiguous_or_unknown_titles(string fileName)
        {
            SceneTitleMatcher.FindBestMatch(_episodes, fileName).Should().BeNull();
        }

        [Test]
        public void should_fall_back_to_folder_name()
        {
            SceneTitleMatcher.FindBestMatch(_episodes, "video_0001", "BlackedRaw - Summer Heat Wave").Id.Should().Be(1);
        }

        [Test]
        public void strict_should_not_match_one_word_title_that_is_a_small_part_of_the_name()
        {
            var episodes = new List<Episode> { new Episode { Id = 10, Title = "Amsterdam!", Actors = new List<Actor>() } };

            SceneTitleMatcher.FindBestMatch(episodes, "Elvira C. a.k.a Leona Queen in Amsterdam").Id.Should().Be(10);
            SceneTitleMatcher.FindBestMatchStrict(episodes, "Elvira C. a.k.a Leona Queen in Amsterdam", "[AMSTERDAM] Red Light Sex Trips - Olec and Alexa").Should().BeNull();
        }

        [Test]
        public void strict_should_match_one_word_title_that_is_most_of_the_name()
        {
            var episodes = new List<Episode> { new Episode { Id = 10, Title = "Amsterdam!", Actors = new List<Actor>() } };

            SceneTitleMatcher.FindBestMatchStrict(episodes, "Amsterdam 1080p").Id.Should().Be(10);
        }

        [Test]
        public void strict_should_match_multi_word_titles()
        {
            SceneTitleMatcher.FindBestMatchStrict(_episodes, "Some.Site.Summer.Heat.Wave.Part.2.With.Ann.Smith.And.Friends.1080p").Id.Should().Be(2);
        }

        [Test]
        public void should_return_tied_scenes_as_candidates()
        {
            var match = SceneTitleMatcher.Match(_episodes, false, "BlackedRaw.Double.Trouble.1080p");

            match.Episode.Should().BeNull();
            match.Candidates.Select(e => e.Id).Should().BeEquivalentTo(new[] { 5, 6 });
        }

        [Test]
        public void should_pick_same_day_scene_by_performers()
        {
            var sameDay = new List<Episode>
            {
                new Episode { Id = 20, Title = "Kitchen Fun", Actors = new List<Actor> { new Actor { Name = "Maria Kazi" } } },
                new Episode { Id = 21, Title = "Garden Fun", Actors = new List<Actor> { new Actor { Name = "Rose Carter" } } }
            };

            SceneTitleMatcher.FindByPerformers(sameDay, "teenytaboo.24.04.22.maria.kazi").Id.Should().Be(20);
            SceneTitleMatcher.FindByPerformers(sameDay, "teenytaboo.24.04.22.someone.else").Should().BeNull();
        }

        [TestCase("[AMSTERDAM] Red Light Sex Trips - Olec and Alexa", "redlightsextrips")]
        [TestCase("_Amateur_ zootje jongens op de wallen - redlight sex trips", "redlightsextrips")]
        [TestCase("ShadySpa - Valerica Steele", "shadyspa")]
        [TestCase("Kimholland.nl - Dit stelletje wil even laten zien wat ze in huis hebben", "kimholland")]
        public void clean_folder_name_should_contain_site_clean_title(string folder, string siteCleanTitle)
        {
            folder.CleanSeriesTitle().Should().Contain(siteCleanTitle);
        }

        [Test]
        public void should_match_by_only_performer_of_the_site()
        {
            SceneTitleMatcher.FindByPerformersOnly(_episodes, null, 1, "BlackedRaw.Ann.Smith.Unknown.Title.1080p").Id.Should().Be(2);
        }

        [Test]
        public void should_not_match_by_performer_with_several_scenes()
        {
            _episodes.Add(new Episode { Id = 7, SeasonNumber = 2024, Title = "Other", AirDate = "2024-05-01", Actors = new List<Actor> { new Actor { Name = "Ann Smith" } } });

            SceneTitleMatcher.FindByPerformersOnly(_episodes, null, 1, "BlackedRaw.Ann.Smith.Unknown.Title").Should().BeNull();
        }

        [Test]
        public void should_pick_performer_scene_by_date_or_year()
        {
            _episodes[1].AirDate = "2021-03-04";
            _episodes.Add(new Episode { Id = 7, SeasonNumber = 2024, Title = "Other", AirDate = "2024-05-01", Actors = new List<Actor> { new Actor { Name = "Ann Smith" } } });

            SceneTitleMatcher.FindByPerformersOnly(_episodes, "2024-05-01", 1, "Ann Smith new scene").Id.Should().Be(7);
            SceneTitleMatcher.FindByPerformersOnly(_episodes, "2021-12-31", 1, "Ann Smith new scene").Id.Should().Be(2);
        }

        [Test]
        public void should_require_minimum_performers_without_date()
        {
            SceneTitleMatcher.FindByPerformersOnly(_episodes, null, 2, "Ann Smith new scene").Should().BeNull();
        }
    }
}

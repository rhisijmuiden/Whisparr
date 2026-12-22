using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.ParserTests
{
    [TestFixture]
    public class SceneSuggesterFixture
    {
        private static Episode Scene(int id, string title, int runtime, params string[] performers)
        {
            return new Episode { Id = id, Title = title, Runtime = runtime, Actors = performers.Select(p => new Actor { Name = p }).ToList() };
        }

        private readonly List<Episode> _cherry = new List<Episode>
        {
            Scene(1, "Redhead Pleasure", 9, "Cherry Candle", "Eva Ray"),
            Scene(2, "Redhead Cherry Candle Pounded Raw", 20, "Cherry Candle", "Dave Candle"),
            Scene(3, "Shower Fun", 11, "Cherry Candle", "Zaawaadi")
        };

        private readonly List<Episode> _numbered = new List<Episode>
        {
            Scene(10, "Big World Swingers 1", 33),
            Scene(11, "Big World Swingers 2", 35),
            Scene(12, "Amateur Party 1", 47)
        };

        [Test]
        public void should_match_title_that_leaves_out_a_word_of_the_site_name()
        {
            SceneSuggester.FindByTitleWords(_cherry, "Cherry Candle", "Cherry-Candle - Redhead Cherry Pounded Raw").Id.Should().Be(2);
        }

        [TestCase("Cherry-Candle - Redhead Raw")]
        [TestCase("Cherry-Candle - Redhead Pounded Raw By Somebody Else Entirely")]
        public void should_not_match_title_with_too_few_or_other_words(string name)
        {
            SceneSuggester.FindByTitleWords(_cherry, "Cherry Candle", name).Should().BeNull();
        }

        [Test]
        public void should_not_match_another_part_of_the_same_title()
        {
            SceneSuggester.FindByTitleWords(_numbered, "Some Site", "Some Site - World Big Swingers 3").Should().BeNull();
            SceneSuggester.FindByTitleWords(_numbered, "Some Site", "Some Site - World Big Swingers 2").Id.Should().Be(11);
        }

        [TestCase("Summer Camp Love Story Part Two", false)]
        [TestCase("Summer Camp Love Story Part II", false)]
        [TestCase("Summer Camp Love Story Hawaii", false)]
        [TestCase("Summer Camp Love Story Part 1", true)]
        [TestCase("Summer Camp Love Story Part 01 Uncut", true)]
        public void should_only_accept_an_extra_word_and_never_a_different_one(string name, bool expected)
        {
            var scenes = new List<Episode> { Scene(1, "Summer Camp Love Story Part One", 30) };

            (SceneSuggester.FindByTitleWords(scenes, "Some Site", name) != null).Should().Be(expected);
        }

        [TestCase("TadpolexStudio - Morning With Sage", "TadPoleXStudio", " - Morning With Sage")]
        [TestCase("Cherry-Candle - Title", "Cherry Candle", " - Title")]
        [TestCase("Blackedraw.22.01.01", "Blacked", "Blackedraw.22.01.01")]
        [TestCase("Something else", "Blacked", "Something else")]
        public void should_take_off_site_name(string name, string site, string expected)
        {
            SceneSuggester.RemoveSiteName(name, site).Should().Be(expected);
        }

        [Test]
        public void should_suggest_scenes_with_a_named_performer_and_put_the_right_length_first()
        {
            var scenes = new List<Episode>
            {
                Scene(1, "New Flatmate", 40, "Haley Reed"),
                Scene(2, "Blonde Visiting", 24, "Haley Reed"),
                Scene(3, "Something Else", 24, "Jane Wilde")
            };

            SceneSuggester.Suggest(scenes, "Site", TimeSpan.FromMinutes(24.3), "Site - Haley Reed 720p").Select(e => e.Id).Should().Equal(2, 1);
        }

        [Test]
        public void should_only_suggest_partial_name_when_length_fits()
        {
            var scenes = new List<Episode> { Scene(1, "Pool Party", 35, "Wine Flame") };

            SceneSuggester.Suggest(scenes, "Site", TimeSpan.FromMinutes(35), "Site - Wine Flaming 720p").Should().ContainSingle();
            SceneSuggester.Suggest(scenes, "Site", TimeSpan.FromMinutes(12), "Site - Wine Flaming 720p").Should().BeEmpty();
            SceneSuggester.Suggest(scenes, "Site", null, "Site - Wine Flaming 720p").Should().BeEmpty();
        }

        [Test]
        public void should_go_by_length_when_name_only_has_site_and_number()
        {
            SceneSuggester.Suggest(_numbered, "Czech Mega Swingers", TimeSpan.FromMinutes(46.6), "Czech Mega Swingers 07").Select(e => e.Id).Should().Equal(12);
        }

        [Test]
        public void should_not_go_by_length_alone_when_name_says_something()
        {
            SceneSuggester.Suggest(_numbered, "Site", TimeSpan.FromMinutes(47), "Site - Luna Rose").Should().BeEmpty();
        }

        [Test]
        public void should_find_scene_by_length_only_when_nothing_else_is_close()
        {
            SceneSuggester.FindByRunTime(_numbered, TimeSpan.FromMinutes(47.2)).Id.Should().Be(12);
            SceneSuggester.FindByRunTime(_numbered, TimeSpan.FromMinutes(34)).Should().BeNull();
            SceneSuggester.FindByRunTime(_numbered, null).Should().BeNull();
        }

        [TestCase(" - Sara Retali And Ruby Sims 720p", true)]
        [TestCase(" - Sara Retali And Martina Smeraldi 720p", false)]
        [TestCase(" - Sara Retali 720p", false)]
        public void should_notice_a_performer_the_scene_does_not_have(string name, bool expected)
        {
            SceneSuggester.NamesOtherPerformer(Scene(1, "Threesome", 30, "Sara Retali", "Martina Smeraldi"), name).Should().Be(expected);
        }
    }
}

using System.Collections.Generic;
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
    }
}

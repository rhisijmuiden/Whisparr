using System.Collections.Generic;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Core.MetadataSource.StashDb;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.MetadataSource.StashDb
{
    [TestFixture]
    public class StashDbSceneMatcherFixture : CoreTest
    {
        private List<Episode> _episodes;

        [SetUp]
        public void Setup()
        {
            _episodes = new List<Episode>
            {
                new Episode { Id = 1, Title = "Summer Heat", AirDate = "2024-06-01", Actors = new List<Actor> { new Actor { Name = "Jane Example" } } },
                new Episode { Id = 2, Title = "Winter Nights Together", AirDate = "2023-01-10", Actors = new List<Actor> { new Actor { Name = "Anna Sample" } } },
                new Episode { Id = 3, Title = "Something Else", AirDate = "2024-06-01", Actors = new List<Actor>() }
            };
        }

        [Test]
        public void should_match_on_date_and_title()
        {
            var scene = new StashDbScene { Title = "Summer Heat", Date = "2024-06-01" };

            StashDbSceneMatcher.FindMatch(_episodes, scene).Id.Should().Be(1);
        }

        [Test]
        public void should_match_on_title_across_years_when_date_differs()
        {
            var scene = new StashDbScene { Title = "Winter Nights Together", Date = "2023-02-11" };

            StashDbSceneMatcher.FindMatch(_episodes, scene).Id.Should().Be(2);
        }

        [Test]
        public void should_match_single_scene_on_date_with_shared_performer()
        {
            var scene = new StashDbScene { Title = "Totally Different Name", Date = "2023-01-10", Performers = new List<string> { "Anna Sample" } };

            StashDbSceneMatcher.FindMatch(_episodes, scene).Id.Should().Be(2);
        }

        [Test]
        public void should_not_match_unrelated_scene()
        {
            var scene = new StashDbScene { Title = "Nothing Alike Here", Date = "2020-01-01" };

            StashDbSceneMatcher.FindMatch(_episodes, scene).Should().BeNull();
        }

        [Test]
        public void should_map_graphql_scene()
        {
            var json = JObject.Parse(@"{""id"":""abc"",""title"":""Summer Heat"",""release_date"":""2024-06-01"",""studio"":{""name"":""Site"",""parent"":{""name"":""Network""}},""performers"":[{""as"":null,""performer"":{""name"":""Jane Example""}},{""as"":""Janie"",""performer"":{""name"":""Jane Other""}}]}");

            var scene = StashDbProxy.Map(json);

            scene.Title.Should().Be("Summer Heat");
            scene.Date.Should().Be("2024-06-01");
            scene.Studio.Should().Be("Site");
            scene.ParentStudio.Should().Be("Network");
            scene.Performers.Should().Equal("Jane Example", "Janie");
        }

        [TestCase("https://stashdb.org/graphql", true)]
        [TestCase("http://localhost:9999/graphql", true)]
        [TestCase("http://192.168.1.20/graphql", true)]
        [TestCase("http://stashbox/graphql", true)]
        [TestCase("http://stashdb.org/graphql", false)]
        [TestCase("ftp://stashdb.org/graphql", false)]
        [TestCase("not a url", false)]
        public void should_only_allow_https_or_local_http(string url, bool allowed)
        {
            StashDbProxy.IsAllowedUrl(url, out _).Should().Be(allowed);
        }
    }
}

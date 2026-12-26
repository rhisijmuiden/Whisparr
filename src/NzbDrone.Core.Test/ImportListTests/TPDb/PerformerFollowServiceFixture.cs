using System.Linq;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Core.ImportLists.TPDb;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.ImportListTests.TPDb
{
    [TestFixture]
    public class PerformerFollowServiceFixture : CoreTest
    {
        [Test]
        public void should_parse_performer_search()
        {
            var json = @"{""data"":[
                {""id"":""8f2c1a6e-0000-4000-8000-000000000001"",""_id"":12,""name"":""Jane Example"",""face"":""https://cdn.example/face.jpg"",""extras"":{""scene_count"":42}},
                {""id"":null,""name"":""No Id""},
                {""_id"":13,""name"":""Old Style"",""image"":""javascript:alert(1)""}
            ]}";

            var results = PerformerFollowService.ParsePerformers(JObject.Parse(json)["data"].OfType<JObject>());

            results.Should().HaveCount(2);
            results[0].Id.Should().Be("8f2c1a6e-0000-4000-8000-000000000001");
            results[0].Image.Should().Be("https://cdn.example/face.jpg");
            results[0].SceneCount.Should().Be(42);
            results[1].Id.Should().Be("13");
            results[1].Image.Should().BeNull();
        }
    }
}

using FluentAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MetadataSource.Tpdb
{
    [TestFixture]
    public class TpdbResourceMapperFixture : CoreTest
    {
        [Test]
        public void should_map_scene()
        {
            var scene = TpdbResourceMapper.MapScene(JObject.Parse(@"{""id"":""uuid"",""_id"":123,""title"":""A Title"",""external_id"":""555"",""description"":""Text"",
                ""date"":""2024-05-06"",""image"":""https://cdn.example/i.jpg"",""duration"":1790,
                ""performers"":[{""id"":""uuid"",""_id"":7,""name"":""Alias"",""parent"":{""id"":""uuid"",""_id"":8,""name"":""Real Name"",""image"":""https://cdn.example/p.jpg"",""extras"":{""gender"":""Female""}}},
                                {""id"":""uuid"",""_id"":9,""name"":""No Parent"",""extra"":{""gender"":""Male""},""parent"":null}]}"));

            scene.ForeignId.Should().Be(123);
            scene.ExternalId.Should().Be("555");
            scene.Year.Should().Be(2024);
            scene.ReleaseDate.Should().Be("2024-05-06");
            scene.Duration.Should().Be(30);
            scene.Image.Should().Be("https://cdn.example/i.jpg");
            scene.Credits.Should().HaveCount(2);
            scene.Credits[0].Name.Should().Be("Real Name");
            scene.Credits[0].ForeignId.Should().Be(8);
            scene.Credits[0].Gender.Should().Be("Female");
            scene.Credits[0].Images.Should().ContainSingle(i => i.CoverType == "headshot");
            scene.Credits[1].Name.Should().Be("No Parent");
            scene.Credits[1].ForeignId.Should().Be(9);
            scene.Credits[1].Gender.Should().Be("Male");
        }

        [Test]
        public void should_survive_missing_and_odd_fields()
        {
            var scene = TpdbResourceMapper.MapScene(JObject.Parse(@"{""_id"":""12"",""title"":[],""date"":""soon"",""duration"":""x"",""background"":{""full"":null,""large"":""https://cdn.example/l.jpg""},""performers"":{},""site"":""x""}"));

            scene.ForeignId.Should().Be(12);
            scene.Title.Should().BeNull();
            scene.Year.Should().Be(0);
            scene.ReleaseDate.Should().BeNull();
            scene.Duration.Should().Be(0);
            scene.Image.Should().Be("https://cdn.example/l.jpg");
            scene.Credits.Should().BeEmpty();
        }

        [Test]
        public void should_prefer_the_code_as_external_id()
        {
            TpdbResourceMapper.MapScene(JObject.Parse(@"{""_id"":1,""external_id"":""9988"",""sku"":""ABC-123""}")).ExternalId.Should().Be("ABC-123");
        }

        [TestCase(0, 0)]
        [TestCase(1, 0)]
        [TestCase(59, 0)]
        [TestCase(60, 1)]
        [TestCase(3600, 60)]
        public void should_convert_duration_to_minutes(int seconds, int minutes)
        {
            TpdbJson.DurationToMinutes(new JValue(seconds)).Should().Be(minutes);
        }
    }
}

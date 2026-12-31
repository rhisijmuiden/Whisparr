using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MetadataSource.Cache;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Movies
{
    [TestFixture]
    public class MovieInfoProxyFixture : CoreTest<MovieInfoProxy>
    {
        // Shaped like an answer of ThePornDB
        private const string Movie = @"{
            ""id"": ""3f1b6a0e-6b0e-4f1c-9f53-0a2f1f1d2c3b"", ""_id"": 1234, ""title"": ""Foo Bar 2"", ""type"": ""Movie"", ""slug"": ""foo-bar-2"",
            ""description"": ""About foo"", ""site_id"": 55, ""date"": ""2011-05-04"", ""url"": ""https://example.org/foo"",
            ""image"": ""https://example.org/image.jpg"", ""back_image"": ""https://example.org/back.jpg"", ""poster"": ""https://example.org/poster.jpg"",
            ""duration"": 7230, ""sku"": null,
            ""posters"": { ""full"": ""https://example.org/full.jpg"", ""large"": ""https://example.org/large.jpg"" },
            ""background"": { ""full"": ""https://example.org/bg-full.jpg"", ""large"": ""https://example.org/bg-large.jpg"" },
            ""performers"": [
                { ""id"": ""a"", ""_id"": 7, ""name"": ""Jane D"", ""image"": ""https://example.org/jane.jpg"", ""parent"": { ""id"": ""b"", ""_id"": 8, ""name"": ""Jane Doe"", ""image"": ""https://example.org/doe.jpg"" } },
                { ""id"": ""c"", ""_id"": 9, ""name"": ""Mary Roe"", ""image"": ""https://example.org/mary.jpg"", ""parent"": null }
            ],
            ""tags"": [ { ""id"": 3, ""name"": ""Drama"" }, { ""id"": 1, ""name"": "" Comedy "" }, { ""id"": 9, ""name"": ""drama"" } ],
            ""site"": { ""uuid"": ""d"", ""id"": 55, ""name"": ""Studio Name (Network)"", ""short_name"": ""studioname"" }
        }";

        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<IConfigService>().SetupGet(s => s.TpdbApiKey).Returns("key");
            Mocker.GetMock<IConfigService>().SetupGet(s => s.MetadataCacheMinutes).Returns(60);
            Mocker.SetConstant<IMetadataResponseCache>(Mocker.Resolve<MetadataResponseCache>());
        }

        private void GivenItem(string json)
        {
            Mocker.GetMock<ITpdbApiClient>().Setup(s => s.GetItem("movies", "1234")).Returns(JObject.Parse(json));
        }

        [Test]
        public void should_read_a_movie()
        {
            GivenItem(Movie);

            var movie = Subject.GetMovie(1234);

            movie.TpdbId.Should().Be(1234);
            movie.Title.Should().Be("Foo Bar 2");
            movie.Overview.Should().Be("About foo");
            movie.ReleaseDate.Should().Be(new DateTime(2011, 5, 4, 0, 0, 0, DateTimeKind.Utc));
            movie.Year.Should().Be(2011);
            movie.Runtime.Should().Be(120);
            movie.StudioTpdbId.Should().Be(55);
            movie.StudioTitle.Should().Be("Studio Name");
            movie.Performers.Select(p => p.Name).Should().Equal("Jane Doe", "Mary Roe");
            movie.Performers[1].Images.Single().RemoteUrl.Should().Be("https://example.org/mary.jpg");
            movie.Images.Single(i => i.CoverType == MediaCoverTypes.Poster).RemoteUrl.Should().Be("https://example.org/large.jpg");
            movie.Images.Single(i => i.CoverType == MediaCoverTypes.Screenshot).RemoteUrl.Should().Be("https://example.org/bg-large.jpg");
        }

        [Test]
        public void should_read_the_tags_as_genres()
        {
            GivenItem(Movie);

            Subject.GetMovie(1234).Genres.Should().Equal("Drama", "Comedy");
        }

        [TestCase("{ }", "")]
        [TestCase(@"{ ""tags"": null }", "")]
        [TestCase(@"{ ""tags"": ""Drama"" }", "")]
        [TestCase(@"{ ""tags"": { ""name"": ""Drama"" } }", "")]
        [TestCase(@"{ ""tags"": [] }", "")]
        [TestCase(@"{ ""tags"": [null, ""text"", 5, [], {}, { ""id"": 2 }, { ""name"": null }, { ""name"": ""  "" }, { ""name"": {} }, { ""name"": ""Drama"" }] }", "Drama")]
        public void should_survive_odd_tags(string json, string expected)
        {
            var item = JObject.Parse(json);
            item["_id"] = 1234;
            item["title"] = "Foo";
            GivenItem(item.ToString());

            string.Join(",", Subject.GetMovie(1234).Genres).Should().Be(expected);
        }

        [Test]
        public void should_treat_a_length_of_one_second_as_unknown()
        {
            GivenItem(Movie.Replace("7230", "1"));

            Subject.GetMovie(1234).Runtime.Should().Be(0);
        }

        [Test]
        public void should_read_a_studio_without_its_scenes()
        {
            Mocker.GetMock<ITpdbApiClient>()
                  .Setup(s => s.GetItem("sites", "55"))
                  .Returns(JObject.Parse(@"{ ""uuid"": ""d"", ""id"": 55, ""name"": ""Studio Name (Network)"", ""description"": ""About"", ""poster"": ""https://example.org/s.jpg"", ""network"": { ""name"": ""Network"" } }"));

            var studio = Subject.GetStudio(55);

            studio.Title.Should().Be("Studio Name");
            studio.Overview.Should().Be("About");
            studio.Network.Should().Be("Network");
            studio.Images.Single().RemoteUrl.Should().Be("https://example.org/s.jpg");
            Mocker.GetMock<ITpdbApiClient>().Verify(s => s.GetPage(It.IsAny<string>(), It.IsAny<IDictionary<string, string>>(), It.IsAny<int>(), It.IsAny<int>()), Times.Never());
        }

        [Test]
        public void should_survive_missing_and_odd_fields()
        {
            GivenItem(@"{ ""_id"": ""1234"", ""title"": "" Foo "", ""date"": ""0000-00-00"", ""duration"": ""x"", ""performers"": [null, ""text"", {}], ""site"": null, ""posters"": [], ""background"": ""x"" }");

            var movie = Subject.GetMovie(1234);

            movie.Title.Should().Be("Foo");
            movie.ReleaseDate.Should().BeNull();
            movie.Runtime.Should().Be(0);
            movie.StudioTpdbId.Should().Be(0);
            movie.Performers.Should().BeEmpty();
            movie.Images.Should().BeEmpty();
        }

        [Test]
        public void should_return_nothing_for_an_unknown_movie()
        {
            Mocker.GetMock<ITpdbApiClient>().Setup(s => s.GetItem("movies", "1234")).Throws(new TpdbNotFoundException("movies", "1234"));

            Subject.GetMovie(1234).Should().BeNull();
        }

        [Test]
        public void should_ask_with_the_right_parameters()
        {
            var queries = new List<string>();

            Mocker.GetMock<ITpdbApiClient>()
                  .Setup(s => s.GetPage("movies", It.IsAny<IDictionary<string, string>>(), 1, It.Is<int>(p => p <= 25)))
                  .Callback<string, IDictionary<string, string>, int, int>((r, q, p, n) => queries.Add(string.Join("&", q.Select(x => $"{x.Key}={x.Value}"))))
                  .Returns(new TpdbPage { Data = new List<JObject> { JObject.Parse(Movie), JObject.Parse(@"{ ""title"": ""No id"" }"), JObject.Parse(Movie) } });

            Subject.Search("foo").Should().ContainSingle();
            Subject.Parse("Foo 2011").Should().ContainSingle();
            Subject.FindByOsHash("abc").Should().ContainSingle();

            queries.Should().Equal("q=foo", "parse=Foo 2011", "hash=abc&hashType=OSHASH");
        }

        [Test]
        public void should_say_that_a_key_is_needed()
        {
            Mocker.GetMock<IConfigService>().SetupGet(s => s.TpdbApiKey).Returns(string.Empty);

            Subject.HasApiKey.Should().BeFalse();
            Assert.Throws<NzbDroneClientException>(() => Subject.Search("foo")).Message.Should().Contain("API key");
        }

        [Test]
        public void should_refuse_the_details_of_another_movie()
        {
            GivenItem(Movie.Replace("1234", "4321"));

            Subject.GetMovie(1234).Should().BeNull();
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_answer_the_same_question_from_memory()
        {
            Mocker.GetMock<ITpdbApiClient>()
                  .Setup(s => s.GetPage("movies", It.IsAny<IDictionary<string, string>>(), 1, It.IsAny<int>()))
                  .Returns(() => new TpdbPage { Data = new List<JObject> { JObject.Parse(Movie) } });

            Subject.Search("foo").Clear();
            Subject.Search("foo").Should().ContainSingle();
            Subject.Parse("foo");

            Mocker.GetMock<ITpdbApiClient>().Verify(s => s.GetPage("movies", It.IsAny<IDictionary<string, string>>(), 1, It.IsAny<int>()), Times.Exactly(2));
        }
    }
}

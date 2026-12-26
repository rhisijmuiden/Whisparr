using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.ImportLists.TPDb;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.Cache;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.ImportListTests.TPDb
{
    [TestFixture]
    public class TPDbImportProxyFixture : CoreTest<TPDbImportProxy>
    {
        private readonly TPDbPerformerSettings _settings = new TPDbPerformerSettings { PerformerId = "77" };

        [SetUp]
        public void Setup()
        {
            Mocker.SetConstant<IMetadataSourceSelector>(Mocker.Resolve<MetadataSourceSelector>());
            Mocker.SetConstant<IMetadataResponseCache>(Mocker.Resolve<MetadataResponseCache>());
        }

        private void GivenProvider(SiteMetadataProvider provider)
        {
            Mocker.GetMock<IConfigService>().SetupGet(c => c.SiteMetadataProvider).Returns(provider);
        }

        [Test]
        public void should_get_scenes_from_theporndb()
        {
            GivenProvider(SiteMetadataProvider.ThePornDb);
            Mocker.GetMock<ITpdbApiClient>()
                  .Setup(c => c.GetPage("performers/77/scenes", It.IsAny<IDictionary<string, string>>(), 1, TpdbListReader.PageSize))
                  .Returns(new TpdbPage
                  {
                      LastPage = 1,
                      Total = 2,
                      Data = JArray.Parse(@"[{""id"":""uuid"",""_id"":1,""site"":{""id"":94,""name"":""Site""}},{""id"":""uuid"",""_id"":2}]").OfType<JObject>().ToList()
                  });

            var scenes = Subject.GetPerformer(_settings);

            scenes.Should().ContainSingle();
            scenes[0].EpisodeId.Should().Be(1);
            scenes[0].SiteId.Should().Be(94);
            scenes[0].SiteName.Should().Be("Site");
        }

        [Test]
        public void should_get_scenes_from_whisparr()
        {
            GivenProvider(SiteMetadataProvider.Whisparr);
            Mocker.GetMock<IHttpClient>()
                  .Setup(c => c.Get(It.IsAny<HttpRequest>()))
                  .Returns<HttpRequest>(r => new HttpResponse(r, new HttpHeader(), @"[{""SiteId"":1,""EpisodeId"":2,""SiteName"":""x""}]"));

            Subject.GetPerformer(_settings).Should().ContainSingle(s => s.EpisodeId == 2);
            Mocker.GetMock<ITpdbApiClient>().Verify(c => c.GetPage(It.IsAny<string>(), It.IsAny<IDictionary<string, string>>(), It.IsAny<int>(), It.IsAny<int>()), Times.Never());
        }

        [Test]
        public void should_say_that_the_key_is_missing_when_testing()
        {
            GivenProvider(SiteMetadataProvider.ThePornDb);
            Mocker.GetMock<ITpdbApiClient>()
                  .Setup(c => c.GetPage(It.IsAny<string>(), It.IsAny<IDictionary<string, string>>(), It.IsAny<int>(), It.IsAny<int>()))
                  .Throws(new TpdbApiKeyMissingException());

            Subject.Test(_settings).ErrorMessage.Should().Contain("API key is required");
            ExceptionVerification.ExpectedErrors(1);
        }
    }
}

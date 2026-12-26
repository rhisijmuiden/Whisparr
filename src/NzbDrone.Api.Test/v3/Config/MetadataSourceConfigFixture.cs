using System.Collections.Generic;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Test.Common;
using Whisparr.Api.V3.Config;

namespace NzbDrone.Api.Test.v3.Config
{
    [TestFixture]
    public class MetadataSourceConfigFixture : TestBase<MetadataSourceConfigController>
    {
        [TestCase("{ \"tpdbApiKey\": \"key\" }", SiteMetadataProvider.ThePornDb)]
        [TestCase("{ \"tpdbApiKey\": \"key\", \"siteMetadataProvider\": \"whisparr\" }", SiteMetadataProvider.Whisparr)]
        public void should_keep_the_source_when_a_client_does_not_send_it(string json, SiteMetadataProvider expected)
        {
            Mocker.GetMock<IConfigService>().SetupGet(s => s.SiteMetadataProvider).Returns(SiteMetadataProvider.ThePornDb);

            Subject.SaveConfig(STJson.Deserialize<MetadataSourceConfigResource>(json));

            Mocker.GetMock<IConfigService>()
                  .Verify(s => s.SaveConfigDictionary(It.Is<Dictionary<string, object>>(d => expected.Equals(d["SiteMetadataProvider"]))), Times.Once());
        }
    }
}

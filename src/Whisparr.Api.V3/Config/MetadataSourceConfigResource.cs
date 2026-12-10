using NzbDrone.Core.Configuration;
using Whisparr.Http.REST;

namespace Whisparr.Api.V3.Config
{
    public class MetadataSourceConfigResource : RestResource
    {
        public string TpdbApiKey { get; set; }
    }

    public static class MetadataSourceConfigResourceMapper
    {
        public static MetadataSourceConfigResource ToResource(IConfigService model)
        {
            return new MetadataSourceConfigResource
            {
                TpdbApiKey = model.TpdbApiKey
            };
        }
    }
}

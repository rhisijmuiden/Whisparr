using NzbDrone.Core.Configuration;
using Whisparr.Http.REST;

namespace Whisparr.Api.V3.Config
{
    public class MetadataSourceConfigResource : RestResource
    {
        public string TpdbApiKey { get; set; }
        public string StashDbApiKey { get; set; }
        public string StashDbUrl { get; set; }
        public int MetadataCacheMinutes { get; set; }
        public bool RejectDuplicateVideos { get; set; }
        public bool AutoRemoveSmallerDuplicates { get; set; }
    }

    public static class MetadataSourceConfigResourceMapper
    {
        public static MetadataSourceConfigResource ToResource(IConfigService model)
        {
            return new MetadataSourceConfigResource
            {
                TpdbApiKey = model.TpdbApiKey,
                StashDbApiKey = model.StashDbApiKey,
                StashDbUrl = model.StashDbUrl,
                MetadataCacheMinutes = model.MetadataCacheMinutes,
                RejectDuplicateVideos = model.RejectDuplicateVideos,
                AutoRemoveSmallerDuplicates = model.AutoRemoveSmallerDuplicates
            };
        }
    }
}

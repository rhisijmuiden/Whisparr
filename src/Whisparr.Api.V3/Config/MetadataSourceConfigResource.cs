using NzbDrone.Core.Configuration;
using NzbDrone.Core.MetadataSource;
using Whisparr.Http.REST;

namespace Whisparr.Api.V3.Config
{
    public class MetadataSourceConfigResource : RestResource
    {
        // Null when a client doesn't know this setting yet, then it stays as it is
        public SiteMetadataProvider? SiteMetadataProvider { get; set; }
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
                SiteMetadataProvider = model.SiteMetadataProvider,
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

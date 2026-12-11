using System;
using System.Collections.Generic;

namespace NzbDrone.Core.MetadataSource
{
    public interface IProvideSiteSummary
    {
        // Fetches a site without putting the (often large) scene list in the metadata cache
        SiteSummary GetSiteSummary(int tpdbId);
    }

    public class SiteSummary
    {
        public SiteSummary()
        {
            Genres = new List<string>();
            Types = new List<string>();
        }

        public int TpdbId { get; set; }
        public string Status { get; set; }
        public string Country { get; set; }
        public string OriginalLanguage { get; set; }
        public string Network { get; set; }
        public List<string> Genres { get; set; }
        public List<string> Types { get; set; }
        public int SceneCount { get; set; }
        public DateTime? FirstRelease { get; set; }
        public DateTime? LastRelease { get; set; }
    }
}

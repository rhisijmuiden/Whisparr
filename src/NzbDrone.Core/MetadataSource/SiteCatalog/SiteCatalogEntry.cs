using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;

namespace NzbDrone.Core.MetadataSource.SiteCatalog
{
    /// <summary>
    /// Local copy of one ThePornDB site, plus the details we work out from the site's scenes
    /// (country, categories, last release) so Browse Sites can filter the whole catalog instantly.
    /// </summary>
    public class SiteCatalogEntry : ModelBase
    {
        public SiteCatalogEntry()
        {
            Categories = new List<string>();
        }

        public int TpdbId { get; set; }
        public string Title { get; set; }
        public string ShortName { get; set; }
        public string Network { get; set; }
        public string Url { get; set; }
        public string Logo { get; set; }
        public string Poster { get; set; }
        public string Favicon { get; set; }

        // ISO 3166 alpha-2 code, worked out from the metadata, the site's domain or its language
        public string Country { get; set; }
        public string Language { get; set; }
        public List<string> Categories { get; set; }

        // True when the metadata source itself marks the site as ended
        public bool MetadataEnded { get; set; }
        public int? SceneCount { get; set; }
        public DateTime? FirstRelease { get; set; }
        public DateTime? LastRelease { get; set; }

        public DateTime ListedAt { get; set; }
        public DateTime? DetailsUpdatedAt { get; set; }
        public string DetailsError { get; set; }
    }
}

namespace NzbDrone.Core.MetadataSource.SiteCatalog
{
    public class SiteBrowseFilter
    {
        public string Term { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 48;

        // all, active, ended or unknown
        public string Status { get; set; }
        public int EndedAfterMonths { get; set; } = SiteActivity.DefaultEndedAfterMonths;
        public string Network { get; set; }
        public string Country { get; set; }
        public string Category { get; set; }
        public string Language { get; set; }
        public bool HideInLibrary { get; set; }

        // title, latest, scenes or network
        public string Sort { get; set; }
    }
}

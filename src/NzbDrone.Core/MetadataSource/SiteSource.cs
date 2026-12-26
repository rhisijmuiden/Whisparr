using System.Collections.Generic;
using NzbDrone.Core.MetadataSource.SkyHook;
using NzbDrone.Core.MetadataSource.SkyHook.Resource;
using NzbDrone.Core.MetadataSource.Tpdb;

namespace NzbDrone.Core.MetadataSource
{
    public interface ISiteSource
    {
        // The site with all of its scenes
        ShowResource GetSite(int tpdbId);
        List<ShowResource> Search(string query);
        SiteSummary GetSummary(int tpdbId);
    }

    public class SiteSource : ISiteSource
    {
        private readonly IMetadataSourceSelector _selector;
        private readonly IWhisparrSiteSource _whisparr;
        private readonly ITpdbSiteSource _thePornDb;

        public SiteSource(IMetadataSourceSelector selector, IWhisparrSiteSource whisparr, ITpdbSiteSource thePornDb)
        {
            _selector = selector;
            _whisparr = whisparr;
            _thePornDb = thePornDb;
        }

        public ShowResource GetSite(int tpdbId)
        {
            return _selector.Select(() => _whisparr.GetSite(tpdbId), () => _thePornDb.GetSite(tpdbId));
        }

        public List<ShowResource> Search(string query)
        {
            return _selector.Select(() => _whisparr.Search(query), () => _thePornDb.Search(query));
        }

        public SiteSummary GetSummary(int tpdbId)
        {
            return _selector.Select(() => SkyHookProxy.MapSiteSummary(_whisparr.GetSite(tpdbId)), () => _thePornDb.GetSummary(tpdbId));
        }
    }
}

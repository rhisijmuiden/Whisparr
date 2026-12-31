using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.MetadataSource.SiteCatalog
{
    public interface ISiteCatalogRepository : IBasicRepository<SiteCatalogEntry>
    {
        List<SiteCatalogEntry> FindByTpdbIds(IEnumerable<int> tpdbIds);
    }

    public class SiteCatalogRepository : BasicRepository<SiteCatalogEntry>, ISiteCatalogRepository
    {
        public SiteCatalogRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<SiteCatalogEntry> FindByTpdbIds(IEnumerable<int> tpdbIds)
        {
            var ids = tpdbIds.Distinct().ToList();

            // The query builder writes the numbers in the query itself, so the limit on parameters doesn't matter
            return ids.Any() ? Query(e => ids.Contains(e.TpdbId)) : new List<SiteCatalogEntry>();
        }
    }
}

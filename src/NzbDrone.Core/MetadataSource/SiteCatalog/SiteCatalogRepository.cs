using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.MetadataSource.SiteCatalog
{
    public interface ISiteCatalogRepository : IBasicRepository<SiteCatalogEntry>
    {
    }

    public class SiteCatalogRepository : BasicRepository<SiteCatalogEntry>, ISiteCatalogRepository
    {
        public SiteCatalogRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }
}

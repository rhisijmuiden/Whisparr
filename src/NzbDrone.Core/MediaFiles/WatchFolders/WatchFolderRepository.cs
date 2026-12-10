using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    public interface IWatchFolderRepository : IBasicRepository<WatchFolder>
    {
    }

    public class WatchFolderRepository : BasicRepository<WatchFolder>, IWatchFolderRepository
    {
        public WatchFolderRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        protected override bool PublishModelEvents => true;
    }

    public interface IWatchFolderItemRepository : IBasicRepository<WatchFolderItem>
    {
        List<WatchFolderItem> GetByWatchFolder(int watchFolderId);
        void DeleteByWatchFolder(int watchFolderId);
    }

    public class WatchFolderItemRepository : BasicRepository<WatchFolderItem>, IWatchFolderItemRepository
    {
        public WatchFolderItemRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<WatchFolderItem> GetByWatchFolder(int watchFolderId)
        {
            return Query(i => i.WatchFolderId == watchFolderId);
        }

        public void DeleteByWatchFolder(int watchFolderId)
        {
            Delete(i => i.WatchFolderId == watchFolderId);
        }
    }
}

using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    /// <summary>
    /// Learned from a manual pick in the review queue: files in this folder (and below it) belong to this site.
    /// </summary>
    public class WatchFolderRule : ModelBase
    {
        public int WatchFolderId { get; set; }
        public string FolderPath { get; set; }
        public int SeriesId { get; set; }
        public DateTime Created { get; set; }
    }

    public interface IWatchFolderRuleRepository : IBasicRepository<WatchFolderRule>
    {
        List<WatchFolderRule> GetByWatchFolder(int watchFolderId);
        void DeleteByWatchFolder(int watchFolderId);
    }

    public class WatchFolderRuleRepository : BasicRepository<WatchFolderRule>, IWatchFolderRuleRepository
    {
        public WatchFolderRuleRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<WatchFolderRule> GetByWatchFolder(int watchFolderId)
        {
            return Query(r => r.WatchFolderId == watchFolderId);
        }

        public void DeleteByWatchFolder(int watchFolderId)
        {
            Delete(r => r.WatchFolderId == watchFolderId);
        }
    }
}

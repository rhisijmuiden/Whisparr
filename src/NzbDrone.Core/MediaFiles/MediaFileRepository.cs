using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.MediaFiles
{
    public interface IMediaFileRepository : IBasicRepository<EpisodeFile>
    {
        List<EpisodeFile> GetFilesBySeries(int seriesId);
        List<EpisodeFile> GetFilesBySeriesIds(List<int> seriesIds);
        List<EpisodeFile> GetFilesBySeason(int seriesId, int seasonNumber);
        List<EpisodeFile> GetFilesWithoutMediaInfo();
        List<EpisodeFile> GetFilesWithRelativePath(int seriesId, string relativePath);
        void DeleteForSeries(List<int> seriesIds);
        List<EpisodeFile> GetFilesByOsHash(string osHash);
        List<EpisodeFile> GetFilesWithoutOsHash(int limit);
        List<EpisodeFile> GetFilesWithDuplicateOsHash();
        List<EpisodeFile> GetFilesWithoutEpisodes();
    }

    public class MediaFileRepository : BasicRepository<EpisodeFile>, IMediaFileRepository
    {
        public MediaFileRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<EpisodeFile> GetFilesBySeries(int seriesId)
        {
            return Query(c => c.SeriesId == seriesId).ToList();
        }

        public List<EpisodeFile> GetFilesBySeriesIds(List<int> seriesIds)
        {
            return Query(c => seriesIds.Contains(c.SeriesId)).ToList();
        }

        public List<EpisodeFile> GetFilesBySeason(int seriesId, int seasonNumber)
        {
            return Query(c => c.SeriesId == seriesId && c.SeasonNumber == seasonNumber).ToList();
        }

        public List<EpisodeFile> GetFilesWithoutMediaInfo()
        {
            return Query(c => c.MediaInfo == null).ToList();
        }

        public List<EpisodeFile> GetFilesWithRelativePath(int seriesId, string relativePath)
        {
            return Query(c => c.SeriesId == seriesId && c.RelativePath == relativePath)
                        .ToList();
        }

        public void DeleteForSeries(List<int> seriesIds)
        {
            Delete(x => seriesIds.Contains(x.SeriesId));
        }

        public List<EpisodeFile> GetFilesByOsHash(string osHash)
        {
            return Query(c => c.OsHash == osHash).ToList();
        }

        public List<EpisodeFile> GetFilesWithoutOsHash(int limit)
        {
            return Query(Builder().Where<EpisodeFile>(c => c.OsHash == null)
                                  .OrderBy($"\"{_table}\".\"Id\" ASC LIMIT {limit}")).ToList();
        }

        public List<EpisodeFile> GetFilesWithDuplicateOsHash()
        {
            // Only pull the rows that share a hash with another file, the library can hold tens of thousands of files.
            var builder = Builder().Where($"\"{_table}\".\"OsHash\" IN (SELECT \"OsHash\" FROM \"{_table}\" WHERE \"OsHash\" IS NOT NULL AND \"OsHash\" != '' GROUP BY \"OsHash\" HAVING COUNT(*) > 1)");

            return Query(builder).ToList();
        }

        public List<EpisodeFile> GetFilesWithoutEpisodes()
        {
            var builder = Builder().Where($"\"{_table}\".\"Id\" NOT IN (SELECT \"EpisodeFileId\" FROM \"Episodes\" WHERE \"EpisodeFileId\" > 0)");

            return Query(builder).ToList();
        }
    }
}

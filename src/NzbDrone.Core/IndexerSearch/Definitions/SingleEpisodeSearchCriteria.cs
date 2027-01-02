using System;
using System.Linq;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.IndexerSearch.Definitions
{
    public class SingleEpisodeSearchCriteria : SearchCriteriaBase
    {
        public string EpisodeTitle { get; set; }
        public DateOnly? ReleaseDate { get; set; }
        public string Performer { get; set; }
        public string ExternalId { get; set; }

        public override string SiteTitle => Episodes?.FirstOrDefault(e => e.IsPerformerScene && !string.IsNullOrWhiteSpace(e.SiteTitle))?.SiteTitle ?? Series.Title;

        public override string ToString()
        {
            return string.Format("[{0} : {1} - {2}]", SiteTitle, Performer, EpisodeTitle);
        }
    }
}

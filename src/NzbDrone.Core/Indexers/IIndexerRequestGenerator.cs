using NzbDrone.Core.IndexerSearch.Definitions;

namespace NzbDrone.Core.Indexers
{
    public interface IIndexerRequestGenerator
    {
        IndexerPageableRequestChain GetRecentRequests();
        IndexerPageableRequestChain GetSearchRequests(SingleEpisodeSearchCriteria searchCriteria);
        IndexerPageableRequestChain GetSearchRequests(SeasonSearchCriteria searchCriteria);

        // Indexers without free text search simply return nothing for site rips.
        IndexerPageableRequestChain GetSearchRequests(SiteRipSearchCriteria searchCriteria)
        {
            return new IndexerPageableRequestChain();
        }

        // Same for movies
        IndexerPageableRequestChain GetSearchRequests(MovieSearchCriteria searchCriteria)
        {
            return new IndexerPageableRequestChain();
        }
    }
}

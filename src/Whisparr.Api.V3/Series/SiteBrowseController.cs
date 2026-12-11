using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.MetadataSource.SiteCatalog;
using NzbDrone.Core.MetadataSource.Tpdb;
using Whisparr.Http;

namespace Whisparr.Api.V3.Series
{
    [V3ApiController("sitebrowse")]
    public class SiteBrowseController : Controller
    {
        private readonly ISiteCatalogService _siteCatalog;

        public SiteBrowseController(ISiteCatalogService siteCatalog)
        {
            _siteCatalog = siteCatalog;
        }

        [HttpGet]
        [Produces("application/json")]
        public SiteBrowsePage Browse([FromQuery] string term,
                                     [FromQuery] int page = 1,
                                     [FromQuery] int pageSize = 50,
                                     [FromQuery] string status = null,
                                     [FromQuery] int endedAfterMonths = SiteActivity.DefaultEndedAfterMonths,
                                     [FromQuery] string network = null,
                                     [FromQuery] string country = null,
                                     [FromQuery] string category = null,
                                     [FromQuery] string language = null,
                                     [FromQuery] bool hideInLibrary = false,
                                     [FromQuery] string sort = null)
        {
            return _siteCatalog.Browse(new SiteBrowseFilter
            {
                Term = term,
                Page = page,
                PageSize = pageSize,
                Status = status,
                EndedAfterMonths = endedAfterMonths,
                Network = network,
                Country = country,
                Category = category,
                Language = language,
                HideInLibrary = hideInLibrary,
                Sort = sort
            });
        }
    }
}

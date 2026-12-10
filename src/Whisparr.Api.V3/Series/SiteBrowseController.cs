using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.MetadataSource.Tpdb;
using Whisparr.Http;

namespace Whisparr.Api.V3.Series
{
    [V3ApiController("sitebrowse")]
    public class SiteBrowseController : Controller
    {
        private readonly IBrowseSites _siteBrowser;

        public SiteBrowseController(IBrowseSites siteBrowser)
        {
            _siteBrowser = siteBrowser;
        }

        [HttpGet]
        [Produces("application/json")]
        public SiteBrowsePage Browse([FromQuery] string term, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
        {
            return _siteBrowser.Browse(term, page, pageSize);
        }
    }
}

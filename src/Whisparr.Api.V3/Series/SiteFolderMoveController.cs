using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Tv;
using Whisparr.Http;

namespace Whisparr.Api.V3.Series
{
    public class SiteFolderMoveRequest
    {
        public string RootFolderPath { get; set; }
        public string FolderName { get; set; }
        public bool MoveFiles { get; set; } = true;
    }

    public class SiteFolderBulkMovePreviewRequest
    {
        public List<int> SeriesIds { get; set; } = new List<int>();
        public string RootFolderPath { get; set; }
    }

    public class SiteFolderMoveResponse
    {
        public SiteFolderMovePreview Preview { get; set; }
        public int? CommandId { get; set; }
    }

    public class SiteOutsideRootFolderResource
    {
        public int Id { get; set; }
        public string Title { get; set; }
        public string TitleSlug { get; set; }
        public string Path { get; set; }
    }

    [V3ApiController("series/move")]
    public class SiteFolderMoveController : Controller
    {
        private readonly ISiteFolderMoveService _siteFolderMoveService;

        public SiteFolderMoveController(ISiteFolderMoveService siteFolderMoveService)
        {
            _siteFolderMoveService = siteFolderMoveService;
        }

        [HttpGet("{id:int}")]
        [Produces("application/json")]
        public SiteFolderMovePreview GetPreview(int id, [FromQuery] string rootFolderPath, [FromQuery] string folderName)
        {
            return _siteFolderMoveService.Preview(id, rootFolderPath, folderName);
        }

        [HttpPost("{id:int}")]
        [Consumes("application/json")]
        [Produces("application/json")]
        public ActionResult<SiteFolderMoveResponse> Move(int id, [FromBody] SiteFolderMoveRequest request)
        {
            var result = _siteFolderMoveService.Move(id, request.RootFolderPath, request.FolderName, request.MoveFiles);
            var response = new SiteFolderMoveResponse { Preview = result.Preview, CommandId = result.CommandId };

            if (!result.Preview.CanMove)
            {
                return BadRequest(response);
            }

            return Accepted(response);
        }

        [HttpPost("bulk-preview")]
        [Consumes("application/json")]
        [Produces("application/json")]
        public List<SiteFolderMovePreview> GetBulkPreview([FromBody] SiteFolderBulkMovePreviewRequest request)
        {
            return _siteFolderMoveService.PreviewBulk(request.SeriesIds, request.RootFolderPath);
        }

        [HttpGet("outside-root")]
        [Produces("application/json")]
        public object GetOutsideRootFolders()
        {
            return _siteFolderMoveService.GetSitesOutsideRootFolders()
                                         .Select(s => new SiteOutsideRootFolderResource
                                         {
                                             Id = s.Id,
                                             Title = s.Title,
                                             TitleSlug = s.TitleSlug,
                                             Path = s.Path
                                         })
                                         .ToList();
        }
    }
}

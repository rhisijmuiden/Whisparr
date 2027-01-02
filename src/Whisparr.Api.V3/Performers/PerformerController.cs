using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.ImportLists.TPDb;
using NzbDrone.Core.Performers;
using Whisparr.Http;

namespace Whisparr.Api.V3.Performers
{
    [V3ApiController("performer")]
    public class PerformerController : Controller
    {
        private readonly IPerformerFollowService _followService;
        private readonly IPerformerSiteCleanupService _cleanupService;

        public PerformerController(IPerformerFollowService followService, IPerformerSiteCleanupService cleanupService)
        {
            _followService = followService;
            _cleanupService = cleanupService;
        }

        [HttpGet("search")]
        [Produces("application/json")]
        public List<PerformerSearchResult> Search([FromQuery] string term)
        {
            return _followService.Search(term);
        }

        [HttpGet("follow")]
        [Produces("application/json")]
        public List<FollowedPerformer> GetFollowed()
        {
            return _followService.GetFollowed();
        }

        [HttpPost("follow")]
        [Consumes("application/json")]
        [Produces("application/json")]
        public FollowedPerformer Follow([FromBody] FollowPerformerRequest request)
        {
            return _followService.Follow(request);
        }

        [HttpDelete("follow/{id:int}")]
        public IActionResult Unfollow(int id)
        {
            _followService.Unfollow(id);

            return Ok(new { });
        }

        [HttpPost("follow/sync")]
        public IActionResult Sync([FromQuery] int? id)
        {
            _followService.SyncNow(id);

            return Accepted();
        }

        [HttpGet("cleanup")]
        [Produces("application/json")]
        public List<PerformerSiteCleanupItem> GetCleanup()
        {
            return _cleanupService.GetCandidates();
        }
    }
}

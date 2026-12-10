using System;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Update;
using Whisparr.Http;

namespace Whisparr.Api.V3.Update
{
    [V3ApiController("update/status")]
    public class UpdateStatusController : Controller
    {
        private readonly IUpdateStatusService _updateStatusService;

        public UpdateStatusController(IUpdateStatusService updateStatusService)
        {
            _updateStatusService = updateStatusService;
        }

        [HttpGet]
        [Produces("application/json")]
        public UpdateStatus Get()
        {
            return _updateStatusService.GetStatus();
        }

        [HttpPost("check")]
        [Produces("application/json")]
        public UpdateStatus Check()
        {
            return _updateStatusService.CheckNow();
        }

        [HttpPut("settings")]
        [Consumes("application/json")]
        [Produces("application/json")]
        public UpdateStatus SaveSettings([FromBody] UpdateSettingsResource resource)
        {
            if (resource == null)
            {
                throw new ValidationException(new[] { new ValidationFailure("resource", "Request body is required") });
            }

            var ownerRepo = string.IsNullOrWhiteSpace(resource.GithubOwnerRepo)
                ? UpdateChannels.DefaultGithubOwnerRepo
                : resource.GithubOwnerRepo.Trim();

            if (!UpdateStatusService.IsValidOwnerRepo(ownerRepo))
            {
                throw new ValidationException(new[] { new ValidationFailure(nameof(resource.GithubOwnerRepo), "Use the form owner/repository, for example rhisijmuiden/Whisparr") });
            }

            if (!Enum.IsDefined(resource.Channel))
            {
                throw new ValidationException(new[] { new ValidationFailure(nameof(resource.Channel), "Unknown update channel") });
            }

            return _updateStatusService.SaveSettings(resource.Channel, resource.UpdateAutomatically, ownerRepo);
        }
    }

    public class UpdateSettingsResource
    {
        public UpdateChannel Channel { get; set; }
        public bool UpdateAutomatically { get; set; }
        public string GithubOwnerRepo { get; set; }
    }
}

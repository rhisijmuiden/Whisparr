using System;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MetadataSource.Cache;
using NzbDrone.Core.MetadataSource.StashDb;
using Whisparr.Http;
using Whisparr.Http.REST;
using Whisparr.Http.REST.Attributes;

namespace Whisparr.Api.V3.Config
{
    [V3ApiController("config/metadatasource")]
    public class MetadataSourceConfigController : ConfigController<MetadataSourceConfigResource>
    {
        private readonly IStashDbProxy _stashDbProxy;
        private readonly IMetadataResponseCache _metadataCache;

        public MetadataSourceConfigController(IConfigService configService, IStashDbProxy stashDbProxy, IMetadataResponseCache metadataCache)
            : base(configService)
        {
            _stashDbProxy = stashDbProxy;
            _metadataCache = metadataCache;
        }

        [RestPutById]
        [Consumes("application/json")]
        public override ActionResult<MetadataSourceConfigResource> SaveConfig([FromBody] MetadataSourceConfigResource resource)
        {
            resource.TpdbApiKey = resource.TpdbApiKey?.Trim() ?? string.Empty;
            resource.StashDbApiKey = resource.StashDbApiKey?.Trim() ?? string.Empty;
            resource.StashDbUrl = resource.StashDbUrl.IsNullOrWhiteSpace() ? "https://stashdb.org/graphql" : resource.StashDbUrl.Trim();
            resource.MetadataCacheMinutes = Math.Clamp(resource.MetadataCacheMinutes, 0, 7 * 24 * 60);

            resource.SiteMetadataProvider ??= _configService.SiteMetadataProvider;

            if (!StashDbProxy.IsAllowedUrl(resource.StashDbUrl, out _))
            {
                throw new BadRequestException("The StashDB URL must use https (plain http only for a local stash-box)");
            }

            var result = base.SaveConfig(resource);

            // New keys or a new lifetime should not be served stale answers from before the change.
            _metadataCache.Clear();

            return result;
        }

        [HttpPost("stashdb/test")]
        [Consumes("application/json")]
        public IActionResult TestStashDb([FromBody] StashDbTestResource resource)
        {
            if (resource.Url.IsNotNullOrWhiteSpace() && !StashDbProxy.IsAllowedUrl(resource.Url.Trim(), out _))
            {
                throw new BadRequestException("The StashDB URL must use https (plain http only for a local stash-box)");
            }

            try
            {
                _stashDbProxy.Test(resource.Url?.Trim(), resource.ApiKey?.Trim());
            }
            catch (StashDbException ex)
            {
                throw new BadRequestException(ex.Message);
            }

            return Ok(new { success = true });
        }

        [HttpGet("cache")]
        [Produces("application/json")]
        public MetadataCacheStatistics GetCacheStatistics()
        {
            return _metadataCache.GetStatistics();
        }

        [HttpDelete("cache")]
        public MetadataCacheStatistics ClearCache()
        {
            _metadataCache.Clear();

            return _metadataCache.GetStatistics();
        }

        protected override MetadataSourceConfigResource ToResource(IConfigService model)
        {
            return MetadataSourceConfigResourceMapper.ToResource(model);
        }
    }

    public class StashDbTestResource
    {
        public string Url { get; set; }
        public string ApiKey { get; set; }
    }
}

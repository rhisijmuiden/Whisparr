using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using FluentValidation.Results;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.Cache;
using NzbDrone.Core.MetadataSource.Tpdb;

namespace NzbDrone.Core.ImportLists.TPDb
{
    public interface ITPDbImportProxy
    {
        List<PerformerScene> GetPerformer(TPDbPerformerSettings settings);
        ValidationFailure Test(TPDbPerformerSettings settings);
    }

    public class TPDbImportProxy : ITPDbImportProxy
    {
        private readonly IHttpClient _httpClient;
        private readonly IConfigFileProvider _configFileProvider;
        private readonly IMetadataSourceSelector _sourceSelector;
        private readonly ITpdbApiClient _tpdbClient;
        private readonly IMetadataResponseCache _cache;
        private readonly Logger _logger;

        public TPDbImportProxy(IHttpClient httpClient,
                               IConfigFileProvider configFileProvider,
                               IMetadataSourceSelector sourceSelector,
                               ITpdbApiClient tpdbClient,
                               IMetadataResponseCache cache,
                               Logger logger)
        {
            _sourceSelector = sourceSelector;
            _tpdbClient = tpdbClient;
            _httpClient = httpClient;
            _cache = cache;
            _configFileProvider = configFileProvider;
            _logger = logger;
        }

        public List<PerformerScene> GetPerformer(TPDbPerformerSettings settings)
        {
            return _cache.Get("performer-scenes", settings.PerformerId, () => FetchScenes(settings));
        }

        public ValidationFailure Test(TPDbPerformerSettings settings)
        {
            try
            {
                // Always ask the API itself when testing, a cached answer would hide a broken connection.
                FetchScenes(settings);
            }
            catch (HttpException ex)
            {
                if (ex.Response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    _logger.Error(ex, "There was an authorization issue. We cannot get the list from the provider.");
                    return new ValidationFailure("", "It seems we are unauthorized to make this request.");
                }

                _logger.Error(ex, "Unable to send test message");
                return new ValidationFailure("", $"We are unable to make the request to that URL. StatusCode: {ex.Response.StatusCode}");
            }
            catch (NzbDroneClientException ex)
            {
                _logger.Error(ex, "Unable to send test message");
                return new ValidationFailure("", ex.Message);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Unable to send test message");
                return new ValidationFailure("", "Unable to send test message");
            }

            return null;
        }

        private List<PerformerScene> FetchScenes(TPDbPerformerSettings settings)
        {
            return _sourceSelector.Select(() => Execute<PerformerScene>(settings), () => FetchFromTpdb(settings.PerformerId?.Trim() ?? string.Empty));
        }

        private List<PerformerScene> FetchFromTpdb(string performerId)
        {
            var scenes = _tpdbClient.GetAll($"performers/{Uri.EscapeDataString(performerId)}/scenes", null);

            // A scene without a site cannot be added, the site is what goes in the library
            return scenes.Where(s => TpdbResourceMapper.GetSiteId(s) > 0)
                         .Select(s => new PerformerScene
                         {
                             SiteId = TpdbResourceMapper.GetSiteId(s).Value,
                             EpisodeId = TpdbJson.ItemId(s).Value,
                             SiteName = TpdbJson.ToText((s["site"] as JObject)?["name"])
                         })
                         .ToList();
        }

        private List<TResource> Execute<TResource>(TPDbPerformerSettings settings)
        {
            var metadataUrl = _configFileProvider.WhisparrMetadata;

            if (string.IsNullOrEmpty(metadataUrl))
            {
                metadataUrl = "https://api.whisparr.com/v3/{route}";
            }

            var url = metadataUrl.Replace("{route}", $"performer/{System.Uri.EscapeDataString(settings.PerformerId?.Trim() ?? string.Empty)}/scenes");
            var request = new HttpRequestBuilder(url).Accept(HttpAccept.Json).Build();
            request.AllowAutoRedirect = true;
            var response = _httpClient.Get(request);
            var results = JsonConvert.DeserializeObject<List<TResource>>(response.Content);

            return results;
        }
    }
}

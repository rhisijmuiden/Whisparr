using System.Collections.Generic;
using System.Net;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MetadataSource.SkyHook.Resource;

namespace NzbDrone.Core.MetadataSource.SkyHook
{
    public interface IWhisparrSiteSource
    {
        ShowResource GetSite(int tpdbId);
        List<ShowResource> Search(string query);
    }

    /// <summary>
    /// Sites and scenes from the Whisparr metadata server.
    /// </summary>
    public class WhisparrSiteSource : IWhisparrSiteSource
    {
        private readonly IHttpClient _httpClient;
        private readonly IHttpRequestBuilderFactory _requestBuilder;

        public WhisparrSiteSource(IHttpClient httpClient, IConfigFileProvider configFileProvider, Logger logger)
        {
            _httpClient = httpClient;

            var metadataUrl = configFileProvider.WhisparrMetadata;

            if (metadataUrl.IsNullOrWhiteSpace())
            {
                metadataUrl = "https://api.whisparr.com/v3/{route}";
            }
            else if (!metadataUrl.Contains("{route}"))
            {
                metadataUrl = metadataUrl.TrimEnd('/') + "/{route}";
            }

            logger.Debug("Whisparr metadata URL: {0}", metadataUrl);

            _requestBuilder = new HttpRequestBuilder(metadataUrl).CreateFactory();
        }

        public ShowResource GetSite(int tpdbId)
        {
            var httpRequest = _requestBuilder.Create()
                                             .SetSegment("route", "site")
                                             .Resource(tpdbId.ToString())
                                             .Build();

            httpRequest.AllowAutoRedirect = true;
            httpRequest.SuppressHttpError = true;

            var httpResponse = _httpClient.Get<ShowResource>(httpRequest);

            if (httpResponse.HasHttpError)
            {
                if (httpResponse.StatusCode == HttpStatusCode.NotFound)
                {
                    throw new SeriesNotFoundException(tpdbId);
                }

                throw new HttpException(httpRequest, httpResponse);
            }

            return httpResponse.Resource;
        }

        public List<ShowResource> Search(string query)
        {
            var httpRequest = _requestBuilder.Create()
                                             .SetSegment("route", "site")
                                             .Resource("search")
                                             .AddQueryParam("q", query)
                                             .Build();

            var httpResponse = _httpClient.Get<List<ShowResource>>(httpRequest);

            return httpResponse.Resource ?? new List<ShowResource>();
        }
    }
}

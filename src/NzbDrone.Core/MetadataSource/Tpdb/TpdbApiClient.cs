using System.Collections.Generic;
using System.Linq;
using System.Net;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;

namespace NzbDrone.Core.MetadataSource.Tpdb
{
    public interface ITpdbApiClient
    {
        JObject GetItem(string resource, string id);
        TpdbPage GetPage(string resource, IDictionary<string, string> query, int page, int perPage);
    }

    public class TpdbPage
    {
        public List<JObject> Data { get; set; } = new List<JObject>();
        public int CurrentPage { get; set; }
        public int LastPage { get; set; }
        public int PerPage { get; set; }
        public int Total { get; set; }
    }

    // TODO(DevPiet): minimal version so section B compiles, replace it with the client of section A (rate limit, retries)
    public class TpdbApiClient : ITpdbApiClient
    {
        private const string BaseUrl = "https://api.theporndb.net";

        private readonly IHttpClient _httpClient;
        private readonly IConfigService _configService;

        public TpdbApiClient(IHttpClient httpClient, IConfigService configService)
        {
            _httpClient = httpClient;
            _configService = configService;
        }

        public JObject GetItem(string resource, string id)
        {
            return Get(new HttpRequestBuilder(BaseUrl).Resource($"{resource}/{id}"))?["data"] as JObject;
        }

        public TpdbPage GetPage(string resource, IDictionary<string, string> query, int page, int perPage)
        {
            var builder = new HttpRequestBuilder(BaseUrl).Resource(resource)
                                                         .AddQueryParam("page", page)
                                                         .AddQueryParam("per_page", perPage);

            foreach (var parameter in query)
            {
                builder.AddQueryParam(parameter.Key, parameter.Value);
            }

            var body = Get(builder);
            var meta = body?["meta"] as JObject;

            return new TpdbPage
            {
                Data = (body?["data"] as JArray)?.OfType<JObject>().ToList() ?? new List<JObject>(),
                CurrentPage = (int?)meta?["current_page"] ?? page,
                LastPage = (int?)meta?["last_page"] ?? page,
                PerPage = (int?)meta?["per_page"] ?? perPage,
                Total = (int?)meta?["total"] ?? 0
            };
        }

        private JObject Get(HttpRequestBuilder builder)
        {
            if (_configService.TpdbApiKey.IsNullOrWhiteSpace())
            {
                throw new TpdbApiKeyMissingException();
            }

            var request = builder.Accept(HttpAccept.Json).Build();
            request.Headers.Add("Authorization", $"Bearer {_configService.TpdbApiKey}");
            request.SuppressHttpError = true;

            var response = _httpClient.Get(request);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new NzbDroneClientException(HttpStatusCode.BadRequest, "ThePornDB rejected the API key. Check it under Settings > Metadata Source.");
            }

            if (response.HasHttpError)
            {
                throw new HttpException(request, response);
            }

            return JObject.Parse(response.Content);
        }
    }
}

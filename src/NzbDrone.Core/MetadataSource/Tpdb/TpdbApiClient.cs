using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;

namespace NzbDrone.Core.MetadataSource.Tpdb
{
    public interface ITpdbApiClient
    {
        // Throws TpdbNotFoundException when ThePornDB does not know the id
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

        // False when the answer had no meta.total: Total is then only a guess and cannot prove that a list is complete
        public bool HasTotal { get; set; } = true;
    }

    /// <summary>
    /// All REST calls to ThePornDB. The API key only travels in the Authorization header, never in a URL, log line or message.
    /// </summary>
    public class TpdbApiClient : ITpdbApiClient
    {
        private const string BaseUrl = "https://api.theporndb.net";

        // Measured: 4 requests per second is blocked after about 25 of them, 40 requests 0.8 seconds apart are fine
        private const double SecondsBetweenRequests = 0.8;
        private const int MaxServerMessageLength = 300;

        internal const int MaxAttempts = 5;
        internal static readonly TimeSpan MaxTotalWait = TimeSpan.FromMinutes(2);
        internal static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(15);

        private readonly IHttpClient _httpClient;
        private readonly IConfigService _configService;
        private readonly Logger _logger;

        public TpdbApiClient(IHttpClient httpClient, IConfigService configService, Logger logger)
        {
            _httpClient = httpClient;
            _configService = configService;
            _logger = logger;
        }

        // Replaced in tests
        internal Action<TimeSpan> Wait { get; set; } = Thread.Sleep;

        public JObject GetItem(string resource, string id)
        {
            var response = Execute($"{resource}/{Uri.EscapeDataString(id)}", null);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new TpdbNotFoundException(resource, id);
            }

            ThrowOnError(response);

            if (ParseJson(response)["data"] is JObject item)
            {
                return item;
            }

            throw new TpdbInvalidAnswerException($"ThePornDB sent an answer without data for {resource} {id}.");
        }

        public TpdbPage GetPage(string resource, IDictionary<string, string> query, int page, int perPage)
        {
            var parameters = new Dictionary<string, string>(query ?? new Dictionary<string, string>())
            {
                ["page"] = page.ToString(),
                ["per_page"] = perPage.ToString()
            };

            var response = Execute(resource, parameters);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new TpdbNotFoundException("list", resource);
            }

            ThrowOnError(response);

            var root = ParseJson(response);

            if (root["data"] is not JArray data)
            {
                throw new TpdbInvalidAnswerException($"ThePornDB sent an answer without data for {resource}.");
            }

            var meta = root["meta"] as JObject;
            var total = TpdbJson.ToInt(meta?["total"]);

            var result = new TpdbPage
            {
                Data = data.OfType<JObject>().ToList(),
                CurrentPage = TpdbJson.ToInt(meta?["current_page"]) ?? page,
                PerPage = TpdbJson.ToInt(meta?["per_page"]) ?? perPage,
                Total = total ?? data.Count,
                HasTotal = total.HasValue
            };

            result.LastPage = TpdbJson.ToInt(meta?["last_page"]) ??
                              (result.PerPage > 0 ? (int)Math.Ceiling(result.Total / (double)result.PerPage) : 1);

            return result;
        }

        private HttpResponse Execute(string path, IDictionary<string, string> parameters)
        {
            var apiKey = _configService.TpdbApiKey?.Trim();

            if (apiKey.IsNullOrWhiteSpace())
            {
                throw new TpdbApiKeyMissingException();
            }

            // .NET puts the whole header value in its error when a header holds such characters
            if (apiKey.Any(c => c <= ' ' || c > '~'))
            {
                throw new TpdbApiKeyRejectedException();
            }

            var waited = TimeSpan.Zero;

            for (var attempt = 1; ; attempt++)
            {
                var request = BuildRequest(path, parameters, apiKey);
                var response = _httpClient.Get(request);

                // Exceptions carry the request along, the key must not travel with them
                request.Headers.Remove("Authorization");

                if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
                {
                    throw new TpdbApiKeyRejectedException();
                }

                if (response.StatusCode != HttpStatusCode.TooManyRequests)
                {
                    return response;
                }

                var tooManyRequests = new TooManyRequestsException(request, response);
                var wait = tooManyRequests.RetryAfter > TimeSpan.Zero ? tooManyRequests.RetryAfter : DefaultRetryAfter;

                if (attempt >= MaxAttempts || waited + wait > MaxTotalWait)
                {
                    _logger.Warn("ThePornDB keeps limiting the number of requests, giving up on {0} after {1} tries", path, attempt);
                    throw tooManyRequests;
                }

                _logger.Debug("ThePornDB limits the number of requests, trying {0} again in {1} seconds", path, (int)wait.TotalSeconds);
                Wait(wait);
                waited += wait;
            }
        }

        private static HttpRequest BuildRequest(string path, IDictionary<string, string> parameters, string apiKey)
        {
            var builder = new HttpRequestBuilder(BaseUrl)
                .Resource(path)
                .Accept(HttpAccept.Json)
                .WithRateLimit(SecondsBetweenRequests);

            foreach (var parameter in parameters ?? new Dictionary<string, string>())
            {
                builder.AddQueryParam(parameter.Key, parameter.Value);
            }

            var request = builder.Build();
            request.Headers.Add("Authorization", $"Bearer {apiKey}");
            request.SuppressHttpError = true;

            return request;
        }

        private void ThrowOnError(HttpResponse response)
        {
            if (response.HasHttpError || response.HasHttpRedirect)
            {
                var message = $"ThePornDB answered {response.Request.Url} with status {(int)response.StatusCode}: {GetServerMessage(response)}";

                _logger.Warn("{0}", message);
                throw new HttpException(response.Request, response, message);
            }
        }

        // The reason the server gives, for example which parameter a 422 is about
        private static string GetServerMessage(HttpResponse response)
        {
            var message = response.Content;

            try
            {
                message = TpdbJson.ToText(JObject.Parse(message)["message"]) ?? message;
            }
            catch (JsonException)
            {
                // Not JSON, show the start of the text itself
            }

            return message.Length > MaxServerMessageLength ? message.Substring(0, MaxServerMessageLength) : message;
        }

        private static JObject ParseJson(HttpResponse response)
        {
            try
            {
                // Dates stay text, otherwise Json.NET turns a release date into a local time
                using var reader = new JsonTextReader(new System.IO.StringReader(response.Content)) { DateParseHandling = DateParseHandling.None };

                return JObject.Load(reader);
            }
            catch (JsonException ex)
            {
                throw new TpdbInvalidAnswerException("ThePornDB sent an answer that is not valid JSON.", ex);
            }
        }
    }
}

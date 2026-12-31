using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Extensions;

namespace NzbDrone.Core.MetadataSource.Tpdb
{
    /// <summary>
    /// Forgiving readers for the JSON of ThePornDB: a field of an unexpected type counts as missing.
    /// </summary>
    public static class TpdbJson
    {
        private static readonly string[] ImageSizes = { "full", "large", "medium", "small", "url" };

        public static int? ToInt(JToken token)
        {
            return token is JValue && int.TryParse(token.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
        }

        public static decimal? ToDecimal(JToken token)
        {
            return token is JValue value && decimal.TryParse(value.ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
        }

        public static string ToText(JToken token)
        {
            var text = token is JValue value ? value.ToString(CultureInfo.InvariantCulture) : null;

            return text.IsNullOrWhiteSpace() ? null : text.Trim();
        }

        /// <summary>
        /// The number of a scene, movie or performer. Their id field is a uuid.
        /// </summary>
        public static int? ItemId(JObject item)
        {
            return ToInt(item?["_id"]);
        }

        /// <summary>
        /// The number of a site. Unlike the other items a site has it in the id field.
        /// </summary>
        public static int? SiteId(JObject site)
        {
            return ToInt(site?["id"]);
        }

        /// <summary>
        /// Images are a plain URL or an object with one URL per size.
        /// </summary>
        public static string ToImageUrl(JToken token)
        {
            var url = token is JObject sizes
                ? ImageSizes.Select(s => ToText(sizes[s])).FirstOrDefault(u => u != null)
                : ToText(token);

            return Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                ? url
                : null;
        }

        /// <summary>
        /// The names in a list of { id, name } items such as tags, in their own order and without doubles.
        /// </summary>
        public static List<string> ToNames(JToken token)
        {
            return (token as JArray ?? new JArray())
                .OfType<JObject>()
                .Select(item => ToText(item["name"]))
                .Where(name => name != null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static DateTime? ToDate(JToken token)
        {
            return DateTime.TryParse(ToText(token), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
                ? date.Date
                : null;
        }

        /// <summary>
        /// ThePornDB counts the length of a video in seconds, the library in whole minutes.
        /// Less than a minute (often 1) means that the length is unknown, which is 0 in the library.
        /// </summary>
        public static int DurationToMinutes(JToken token)
        {
            var seconds = ToInt(token) ?? 0;

            return seconds < 60 ? 0 : (int)Math.Round(seconds / 60.0);
        }
    }
}

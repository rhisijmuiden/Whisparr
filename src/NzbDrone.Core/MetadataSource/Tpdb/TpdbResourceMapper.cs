using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NzbDrone.Core.MetadataSource.SkyHook.Resource;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MetadataSource.Tpdb
{
    /// <summary>
    /// Turns ThePornDB JSON into the resources of the Whisparr metadata server, so both sources share one mapping to the library.
    /// </summary>
    public static class TpdbResourceMapper
    {
        public static ShowResource MapSite(JObject site)
        {
            var show = new ShowResource
            {
                ForeignId = TpdbJson.SiteId(site).GetValueOrDefault(),
                Title = TpdbJson.ToText(site["name"]),
                Overview = TpdbJson.ToText(site["description"]),
                Network = TpdbJson.ToText((site["network"] as JObject)?["name"]) ?? TpdbJson.ToText((site["parent"] as JObject)?["name"])
            };

            var rating = TpdbJson.ToDecimal(site["rating"]);

            if (rating > 0)
            {
                show.Rating = new RatingResource { Value = rating.Value };
            }

            AddImage(show.Images, "poster", site["poster"]);
            AddImage(show.Images, "logo", site["logo"]);

            return show;
        }

        public static EpisodeResource MapScene(JObject scene)
        {
            var date = TpdbJson.ToDate(scene["date"]);

            return new EpisodeResource
            {
                ForeignId = TpdbJson.ItemId(scene).GetValueOrDefault(),
                ExternalId = GetExternalId(scene),
                Title = TpdbJson.ToText(scene["title"]),
                Overview = TpdbJson.ToText(scene["description"]),
                Type = TpdbJson.ToText(scene["type"]),

                // A scene without a date stays in the list (year 0), leaving it out would delete it from the library
                Year = date?.Year ?? 0,
                ReleaseDate = date?.ToString(Episode.AIR_DATE_FORMAT),
                Duration = TpdbJson.DurationToMinutes(scene["duration"]),
                Image = TpdbJson.ToImageUrl(scene["image"]) ?? TpdbJson.ToImageUrl(scene["background"]) ?? TpdbJson.ToImageUrl(scene["posters"]) ?? TpdbJson.ToImageUrl(scene["poster"]),
                Credits = MapPerformers(scene)
            };
        }

        public static int? GetSiteId(JObject scene)
        {
            return TpdbJson.SiteId(scene["site"] as JObject) ?? TpdbJson.ToInt(scene["site_id"]);
        }

        public static List<ActorResource> MapPerformers(JObject scene)
        {
            return (scene["performers"] as JArray ?? new JArray())
                .OfType<JObject>()
                .Select(MapPerformer)
                .Where(p => p.Name != null)
                .ToList();
        }

        // A performer of a scene is the name used on that site, the parent is the person
        private static ActorResource MapPerformer(JObject performer)
        {
            var parent = performer["parent"] as JObject;
            var person = TpdbJson.ToText(parent?["name"]) != null ? parent : performer;

            var actor = new ActorResource
            {
                ForeignId = TpdbJson.ItemId(person).GetValueOrDefault(),
                Name = TpdbJson.ToText(person["name"]),
                Gender = GetGender(person) ?? GetGender(performer),
                Images = new List<ImageResource>()
            };

            AddImage(actor.Images, "headshot", TpdbJson.ToImageUrl(person["image"]) ?? TpdbJson.ToImageUrl(performer["image"]));

            return actor;
        }

        private static string GetGender(JObject performer)
        {
            return TpdbJson.ToText((performer["extras"] as JObject)?["gender"]) ?? TpdbJson.ToText((performer["extra"] as JObject)?["gender"]);
        }

        // The library matches files on codes such as ABC-123 with this field, so prefer the field that holds such a code
        private static string GetExternalId(JObject scene)
        {
            var candidates = new[] { TpdbJson.ToText(scene["external_id"]), TpdbJson.ToText(scene["sku"]) };

            return candidates.FirstOrDefault(c => Parser.Parser.ParseExternalId(c) != null) ?? candidates.FirstOrDefault(c => c != null);
        }

        private static void AddImage(List<ImageResource> images, string coverType, JToken token)
        {
            var url = TpdbJson.ToImageUrl(token);

            if (url != null)
            {
                images.Add(new ImageResource { CoverType = coverType, Url = url });
            }
        }
    }
}

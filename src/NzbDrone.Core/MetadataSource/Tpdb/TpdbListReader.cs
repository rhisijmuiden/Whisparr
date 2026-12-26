using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace NzbDrone.Core.MetadataSource.Tpdb
{
    public static class TpdbListReader
    {
        // /scenes refused 100 with a 422 and the real maximum is not documented, so this is on the safe side.
        // ShouldRefreshSeries keeps the number of requests down.
        public const int PageSize = 25;

        /// <summary>
        /// Reads every page of a list, or throws. A refresh deletes scenes that are missing from the answer,
        /// so this never returns a part of the list.
        /// </summary>
        /// <param name="client">The ThePornDB client.</param>
        /// <param name="resource">The list, such as scenes.</param>
        /// <param name="query">Filters for the list.</param>
        /// <param name="verifyPage">Called for every page before the next one is asked, throws when the page is not what was asked for.</param>
        public static List<JObject> GetAll(this ITpdbApiClient client, string resource, IDictionary<string, string> query, Action<TpdbPage> verifyPage = null)
        {
            var items = new Dictionary<int, JObject>();
            var total = 0;
            var lastPage = 1;

            for (var pageNumber = 1; pageNumber <= lastPage; pageNumber++)
            {
                var page = client.GetPage(resource, query, pageNumber, PageSize);

                if (!page.HasTotal)
                {
                    throw new TpdbInvalidAnswerException($"ThePornDB did not say how many items {resource} has, so the list cannot be checked.");
                }

                verifyPage?.Invoke(page);

                var known = items.Count;

                foreach (var item in page.Data)
                {
                    var id = TpdbJson.ItemId(item) ?? throw new TpdbInvalidAnswerException($"ThePornDB sent an item without a number in {resource}.");
                    items[id] = item;
                }

                total = Math.Max(total, page.Total);
                lastPage = page.LastPage;

                // An empty page, or one with nothing new: asking for more pages gives no other answer
                if (items.Count == known)
                {
                    break;
                }
            }

            if (items.Count < total)
            {
                throw new TpdbInvalidAnswerException($"ThePornDB sent {items.Count} of the {total} items of {resource}. Nothing was changed, try again later.");
            }

            return items.Values.ToList();
        }
    }
}

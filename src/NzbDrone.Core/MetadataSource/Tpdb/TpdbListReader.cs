using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace NzbDrone.Core.MetadataSource.Tpdb
{
    public static class TpdbListReader
    {
        // The most ThePornDB allows, more gives a 422
        public const int PageSize = 25;

        // Without an order the pages overlap: one scene comes twice and another one never
        internal const string OrderParameter = "orderBy";
        internal const string NewestReleaseFirst = "recently_released";
        internal const string NewestAddedFirst = "recently_created";

        // Other page borders for the second try, for lists that ignore the order (the scenes of a performer)
        internal const int SecondTryPageSize = 24;

        // ThePornDB never says there are more, so at this total nobody knows what is missing
        internal const int MaxTotal = 10000;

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
            var total = ReadPages(client, resource, query, PageSize, verifyPage, items);

            if (items.Count < total)
            {
                // Items on the border of two pages can fall through, in another order those borders are elsewhere
                var otherOrder = new Dictionary<string, string>(query ?? new Dictionary<string, string>()) { [OrderParameter] = NewestAddedFirst };

                total = Math.Max(total, ReadPages(client, resource, otherOrder, SecondTryPageSize, verifyPage, items));
            }

            if (items.Count < total)
            {
                throw new TpdbInvalidAnswerException($"ThePornDB sent {items.Count} of the {total} items of {resource}. Nothing was changed, try again later.");
            }

            return items.Values.ToList();
        }

        private static int ReadPages(ITpdbApiClient client, string resource, IDictionary<string, string> query, int pageSize, Action<TpdbPage> verifyPage, Dictionary<int, JObject> items)
        {
            var seen = new HashSet<int>();
            var total = 0;
            var lastPage = 1;

            for (var pageNumber = 1; pageNumber <= lastPage; pageNumber++)
            {
                var page = client.GetPage(resource, query, pageNumber, pageSize);

                if (!page.HasTotal)
                {
                    throw new TpdbInvalidAnswerException($"ThePornDB did not say how many items {resource} has, so the list cannot be checked.");
                }

                verifyPage?.Invoke(page);

                if (page.Total >= MaxTotal)
                {
                    throw new TpdbInvalidAnswerException($"ThePornDB shows at most {MaxTotal} items of {resource}, and this list has that many or more. Nothing was changed.");
                }

                var known = seen.Count;

                foreach (var item in page.Data)
                {
                    var id = TpdbJson.ItemId(item) ?? throw new TpdbInvalidAnswerException($"ThePornDB sent an item without a number in {resource}.");
                    seen.Add(id);
                    items[id] = item;
                }

                total = Math.Max(total, page.Total);
                lastPage = page.LastPage;

                // An empty page, or one with nothing new: asking for more pages gives no other answer
                if (seen.Count == known)
                {
                    break;
                }
            }

            return total;
        }
    }
}

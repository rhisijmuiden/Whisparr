using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.IndexerSearch.Definitions
{
    /// <summary>
    /// Search for one complete movie. Releases carry its title and year, not the studio and a date like scenes do.
    /// </summary>
    public class MovieSearchCriteria : SearchCriteriaBase
    {
        private static readonly Regex Apostrophe = new Regex(@"['\u0060\u00B4\u2018\u2019]", RegexOptions.Compiled);
        private static readonly Regex NonWord = new Regex(@"[\W_]+", RegexOptions.Compiled);

        public Episode Movie => Episodes.First();

        public IEnumerable<string> GetSearchTerms()
        {
            var title = Apostrophe.Replace(Movie.Title ?? string.Empty, string.Empty).Replace("&", "and");
            title = NonWord.Replace(title.RemoveDiacritics(), " ").Trim();

            if (title.IsNullOrWhiteSpace())
            {
                yield break;
            }

            var year = Movie.GetMovieYear();

            if (year.HasValue)
            {
                yield return $"{title} {year}";
            }

            yield return title;
        }

        public override string ToString()
        {
            return $"[{Series.Title} : {Movie.Title} ({Movie.GetMovieYear()})]";
        }
    }
}

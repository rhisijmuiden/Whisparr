using System;
using System.Globalization;
using System.Text.RegularExpressions;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Movies
{
    public static class MovieExtensions
    {
        // Season number of a movie without a release date. Not 0: that marks a special, which skips the sample check.
        public const int UnknownYearSeason = 1;

        private static readonly Regex StudioSuffix = new Regex(@"\s*\([^()]*\)\s*$", RegexOptions.Compiled);

        public static int? GetMovieYear(this Episode movie)
        {
            if (DateTime.TryParseExact(movie.AirDate, Episode.AIR_DATE_FORMAT, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                return date.Year;
            }

            return movie.SeasonNumber > UnknownYearSeason ? movie.SeasonNumber : null;
        }

        // ThePornDB adds the network or country to some studios: "Digital Playground (Aylo)"
        public static string CleanStudioName(string name)
        {
            if (name.IsNullOrWhiteSpace())
            {
                return name;
            }

            var cleaned = StudioSuffix.Replace(name, string.Empty).Trim();

            return cleaned.IsNullOrWhiteSpace() ? name.Trim() : cleaned;
        }
    }
}

using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Movies
{
    public static class MovieRelease
    {
        /// <summary>
        /// Release info for a name that was matched to a movie. Movie names don't parse like scenes (site and date) do.
        /// </summary>
        public static ParsedEpisodeInfo CreateInfo(string name, Episode movie, Series studio)
        {
            return new ParsedEpisodeInfo
            {
                ReleaseTitle = name,
                SeriesTitle = studio?.Title,
                SeriesTitleInfo = new SeriesTitleInfo { Title = studio?.Title },
                Quality = QualityParser.ParseQuality(name),
                Languages = LanguageParser.ParseLanguages(name),
                ReleaseGroup = Parser.Parser.ParseReleaseGroup(name),
                MovieTpdbId = movie.TvdbId
            };
        }

        /// <summary>Names with a release date ("site.24.05.01.title") are scenes.</summary>
        public static bool IsSceneName(string name)
        {
            return name.IsNotNullOrWhiteSpace() && Parser.Parser.ParseTitle(name)?.AirDate.IsNotNullOrWhiteSpace() == true;
        }

        public static bool IsMovie(this RemoteEpisode remoteEpisode)
        {
            return remoteEpisode?.Episodes != null && remoteEpisode.Episodes.Any() && remoteEpisode.Episodes.All(e => e.IsMovie);
        }
    }
}

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    public class WatchFolderMatch
    {
        public Series Series { get; set; }
        public string MatchedBy { get; set; }
        public List<string> Tried { get; set; } = new List<string>();
    }

    public interface IWatchFolderSeriesResolver
    {
        WatchFolderMatch Resolve(string watchFolderPath, string filePath);
    }

    /// <summary>
    /// Finds the site of a loose file in a watch folder. Collections are rarely named like releases,
    /// so besides the file name this also looks at scene titles and at every folder up to the watch folder
    /// ("Brazzers Collection 2015/…", "SiteRips/Blacked/2019/…").
    /// </summary>
    public class WatchFolderSeriesResolver : IWatchFolderSeriesResolver
    {
        // Short site names ("Tushy", "Vixen") are fine as a prefix, but anything shorter matches too much
        private const int MinimumPrefixLength = 4;

        // Words that collection folders add to a site name and that never belong to it
        private static readonly Regex CollectionNoiseRegex = new Regex(
            @"\b(?:complete|full|mega|ultimate|best\s+of|collection|collected|siterip|site[\s._-]*rip|rips?|pack|megapack|archive|backup|dump|bundle|scenes?|videos?|clips?|hd|fhd|uhd|sd|xxx|1080p|720p|2160p|480p|4k|web[\s._-]*dl|mp4|part\s*\d+)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex YearRangeRegex = new Regex(@"\b(?:19|20)\d{2}(?:\s*[-–_~]\s*(?:19|20)?\d{2})?\b", RegexOptions.Compiled);
        private static readonly Regex BracketRegex = new Regex(@"[\[\(\{][^\]\)\}]*[\]\)\}]", RegexOptions.Compiled);
        private static readonly Regex SeparatorRegex = new Regex(@"[\s._\-+,&]+", RegexOptions.Compiled);

        private readonly IParsingService _parsingService;
        private readonly ISeriesService _seriesService;
        private readonly IEpisodeService _episodeService;
        private readonly IFindScenesByTitle _sceneTitleLookup;
        private readonly Logger _logger;

        public WatchFolderSeriesResolver(IParsingService parsingService,
                                         ISeriesService seriesService,
                                         IEpisodeService episodeService,
                                         IFindScenesByTitle sceneTitleLookup,
                                         Logger logger)
        {
            _parsingService = parsingService;
            _seriesService = seriesService;
            _episodeService = episodeService;
            _sceneTitleLookup = sceneTitleLookup;
            _logger = logger;
        }

        public WatchFolderMatch Resolve(string watchFolderPath, string filePath)
        {
            var result = new WatchFolderMatch();
            var fileName = Path.GetFileNameWithoutExtension(filePath);
            var folders = GetFolderNames(watchFolderPath, filePath);

            // 1. Release style file name: "Site.22.03.14.Performer.Title.mp4"
            result.Tried.Add("FileName");
            var series = _parsingService.GetSeries(fileName);

            if (series != null)
            {
                return Found(result, series, "FileName");
            }

            // 2. Studio code in the file name: "MIKR-058.mp4"
            var externalId = Parser.Parser.ParseExternalIdFromFilename(Path.GetFileName(filePath));

            if (externalId.IsNotNullOrWhiteSpace())
            {
                result.Tried.Add("ExternalId");
                var episode = _episodeService.FindByExternalId(externalId);

                if (episode != null)
                {
                    series = _seriesService.GetSeries(episode.SeriesId);

                    if (series != null)
                    {
                        return Found(result, series, "ExternalId");
                    }
                }
            }

            // 3. Scene title in the file name or in the folder it is in, across all sites and years
            result.Tried.Add("SceneTitle");
            var scene = _sceneTitleLookup.FindScene(new[] { fileName }.Concat(folders.Take(1)).ToArray());

            if (scene != null)
            {
                series = _seriesService.GetSeries(scene.SeriesId);

                if (series != null)
                {
                    return Found(result, series, "SceneTitle");
                }
            }

            // 4. A folder named after the site, nearest folder first
            foreach (var folder in folders)
            {
                result.Tried.Add($"Folder:{folder}");
                series = FindSeriesByFolderName(folder);

                if (series != null)
                {
                    return Found(result, series, $"Folder:{folder}");
                }
            }

            // 5. Performers named in the file or folder name, across all sites
            result.Tried.Add("Performers");
            var airDate = Parser.Parser.ParseTitle(fileName)?.AirDate;
            scene = _sceneTitleLookup.FindSceneByPerformers(airDate, new[] { fileName }.Concat(folders.Take(1)).ToArray());

            if (scene != null)
            {
                series = _seriesService.GetSeries(scene.SeriesId);

                if (series != null)
                {
                    return Found(result, series, "Performers");
                }
            }

            return result;
        }

        public static string CleanCollectionName(string folderName)
        {
            if (folderName.IsNullOrWhiteSpace())
            {
                return string.Empty;
            }

            var name = BracketRegex.Replace(folderName, " ");
            name = SeparatorRegex.Replace(name, " ");
            name = YearRangeRegex.Replace(name, " ");
            name = CollectionNoiseRegex.Replace(name, " ");

            return Regex.Replace(name, @"\s+", " ").Trim();
        }

        private Series FindSeriesByFolderName(string folder)
        {
            var cleaned = CleanCollectionName(folder);

            if (cleaned.IsNullOrWhiteSpace())
            {
                return null;
            }

            var series = _seriesService.FindByTitle(folder) ??
                         _seriesService.FindByTitle(cleaned) ??
                         _parsingService.GetSeries(folder);

            if (series != null)
            {
                return series;
            }

            // "BrazzersExxtra2015" style: only accept a site that starts the folder name, so a short site
            // name somewhere in the middle of an unrelated folder name does not grab its files.
            var inexact = _seriesService.FindByTitleInexact(cleaned);
            var cleanFolder = cleaned.CleanSeriesTitle();

            if (inexact?.CleanTitle != null &&
                inexact.CleanTitle.Length >= MinimumPrefixLength &&
                cleanFolder.StartsWith(inexact.CleanTitle))
            {
                return inexact;
            }

            return null;
        }

        public static List<string> GetFolderNames(string watchFolderPath, string filePath)
        {
            var names = new List<string>();
            var root = watchFolderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var directory = Path.GetDirectoryName(filePath);

            while (directory.IsNotNullOrWhiteSpace() &&
                   directory.Length > root.Length &&
                   !directory.PathEquals(root))
            {
                names.Add(Path.GetFileName(directory));
                directory = Path.GetDirectoryName(directory);
            }

            return names;
        }

        private WatchFolderMatch Found(WatchFolderMatch result, Series series, string matchedBy)
        {
            _logger.Debug("Watch folder file matched to site '{0}' by {1}", series.Title, matchedBy);
            result.Series = series;
            result.MatchedBy = matchedBy;

            return result;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Movies
{
    /// <summary>A movie to compare with: a row of the library, a search result of ThePornDB, or both.</summary>
    public class MovieCandidate
    {
        public Episode Movie { get; set; }
        public Series Studio { get; set; }
        public MovieInfo Info { get; set; }

        public string Title => Movie?.Title ?? Info.Title;
        public string StudioTitle => Studio?.Title ?? Info?.StudioTitle;
        public int? Year => Movie != null ? Movie.GetMovieYear() : Info.Year;
        public int Runtime => Movie?.Runtime ?? Info.Runtime;
        public IEnumerable<string> Performers => (Movie?.Actors ?? Info?.Performers ?? new List<Actor>()).Select(a => a.Name);

        public override string ToString()
        {
            return Year.HasValue ? $"{Title} ({Year}) - {StudioTitle}" : $"{Title} - {StudioTitle}";
        }
    }

    public class MovieMatch
    {
        public const string ByHash = "MovieHash";
        public const string ByTitle = "MovieTitle";

        /// <summary>Set when it is sure enough to import without asking.</summary>
        public MovieCandidate Match { get; set; }
        public string MatchedBy { get; set; }

        /// <summary>Movies it could be, best one first.</summary>
        public List<MovieCandidate> Candidates { get; set; } = new List<MovieCandidate>();

        /// <summary>Why ThePornDB could not be asked.</summary>
        public string LookupError { get; set; }
    }

    public interface IMovieMatchService
    {
        List<MovieCandidate> GetLibrary();

        /// <summary>Movie of the library that a file is, by file name and then folder name.</summary>
        MovieMatch MatchLibrary(string path, List<MovieCandidate> library, TimeSpan? runTime = null);

        /// <summary>Movie of the library for a release name, null when it fits none or more than one.</summary>
        MovieCandidate MatchRelease(string releaseTitle, List<MovieCandidate> library);

        /// <summary>Video hash at ThePornDB, then the library, then a title search at ThePornDB.</summary>
        MovieMatch MatchAnywhere(string path);
    }

    public class MovieMatchService : IMovieMatchService
    {
        // The length of a video says it is not this movie when it differs more than both of these
        private const int RuntimeMarginMinutes = 10;
        private const double RuntimeMargin = 0.2;

        // Shorter than this is a scene, or a movie nobody would miss
        private const int MinimumMovieMinutes = 20;

        private const int MaximumCandidates = 5;

        private readonly IEpisodeService _episodeService;
        private readonly ISeriesService _seriesService;
        private readonly IProvideMovieInfo _movieInfo;
        private readonly IVideoHashService _videoHashService;
        private readonly IVideoFileInfoReader _videoFileInfoReader;
        private readonly IDiskProvider _diskProvider;
        private readonly Logger _logger;

        public MovieMatchService(IEpisodeService episodeService,
                                 ISeriesService seriesService,
                                 IProvideMovieInfo movieInfo,
                                 IVideoHashService videoHashService,
                                 IVideoFileInfoReader videoFileInfoReader,
                                 IDiskProvider diskProvider,
                                 Logger logger)
        {
            _episodeService = episodeService;
            _seriesService = seriesService;
            _movieInfo = movieInfo;
            _videoHashService = videoHashService;
            _videoFileInfoReader = videoFileInfoReader;
            _diskProvider = diskProvider;
            _logger = logger;
        }

        public List<MovieCandidate> GetLibrary()
        {
            var movies = _episodeService.GetMovies() ?? new List<Episode>();

            if (movies.Empty())
            {
                return new List<MovieCandidate>();
            }

            var studios = _seriesService.GetSeries(movies.Select(m => m.SeriesId).Distinct()).ToDictionary(s => s.Id);

            return movies.Where(m => studios.ContainsKey(m.SeriesId))
                         .Select(m => new MovieCandidate { Movie = m, Studio = studios[m.SeriesId] })
                         .ToList();
        }

        public MovieMatch MatchLibrary(string path, List<MovieCandidate> library, TimeSpan? runTime = null)
        {
            return Decide(GetNames(path), library, runTime);
        }

        public MovieCandidate MatchRelease(string releaseTitle, List<MovieCandidate> library)
        {
            if (releaseTitle.IsNullOrWhiteSpace() || library.Empty() || MovieRelease.IsSceneName(releaseTitle))
            {
                return null;
            }

            return Decide(new List<string> { releaseTitle }, library, null).Match;
        }

        public MovieMatch MatchAnywhere(string path)
        {
            var names = GetNames(path);
            var runTime = _videoFileInfoReader.GetRunTime(path);

            if (names.Empty() || (runTime > TimeSpan.Zero && runTime.Value.TotalMinutes < MinimumMovieMinutes))
            {
                return new MovieMatch();
            }

            string lookupError = null;

            if (_movieInfo.HasApiKey)
            {
                try
                {
                    var byHash = MatchByHash(path);

                    if (byHash != null)
                    {
                        return byHash;
                    }
                }
                catch (Exception ex)
                {
                    _logger.Warn("ThePornDB movie lookup by hash failed for '{0}': {1}", path, ex.Message);
                    lookupError = ex.Message;
                }
            }

            var inLibrary = MatchLibrary(path, GetLibrary(), runTime);
            inLibrary.LookupError = lookupError;

            if (inLibrary.Match != null || lookupError != null || !_movieInfo.HasApiKey)
            {
                return inLibrary;
            }

            try
            {
                var online = MatchOnline(names, runTime);
                online.Candidates = inLibrary.Candidates.Concat(online.Candidates)
                                             .DistinctBy(c => c.Movie?.TvdbId ?? c.Info.TpdbId)
                                             .Take(MaximumCandidates)
                                             .ToList();

                return online;
            }
            catch (Exception ex)
            {
                _logger.Warn("ThePornDB movie search failed for '{0}': {1}", path, ex.Message);
                inLibrary.LookupError = ex.Message;

                return inLibrary;
            }
        }

        private MovieMatch MatchByHash(string path)
        {
            var hash = _videoHashService.TryComputeHash(path);

            if (hash.IsNullOrWhiteSpace())
            {
                return null;
            }

            var found = _movieInfo.FindByOsHash(hash).Select(ToCandidate).ToList();

            if (found.Empty())
            {
                return null;
            }

            _logger.Debug("ThePornDB knows '{0}' by its hash as {1}", path, string.Join(", ", found));

            return found.Count == 1
                ? new MovieMatch { Match = found[0], MatchedBy = MovieMatch.ByHash }
                : new MovieMatch { Candidates = found.Take(MaximumCandidates).ToList() };
        }

        private MovieMatch MatchOnline(List<string> names, TimeSpan? runTime)
        {
            var result = new MovieMatch();

            foreach (var name in names)
            {
                var title = MovieTitleMatcher.GetSearchTitle(name);

                if (title.IsNullOrWhiteSpace())
                {
                    continue;
                }

                var year = MovieTitleMatcher.GetYear(name);

                // The parser of ThePornDB copes with studio names in the title, the search finds other releases with the same title
                var found = _movieInfo.Parse(year.HasValue ? $"{title} {year}" : title)
                                      .Concat(_movieInfo.Search(title))
                                      .DistinctBy(m => m.TpdbId)
                                      .Select(ToCandidate)
                                      .ToList();

                var match = Decide(new List<string> { name }, found, runTime);

                if (match.Match != null)
                {
                    return match;
                }

                result.Candidates.AddRange(match.Candidates);
            }

            return result;
        }

        private MovieCandidate ToCandidate(MovieInfo info)
        {
            var movie = _episodeService.FindMovie(info.TpdbId);

            return new MovieCandidate
            {
                Info = info,
                Movie = movie,
                Studio = movie == null ? null : _seriesService.GetSeries(movie.SeriesId)
            };
        }

        private MovieMatch Decide(List<string> names, List<MovieCandidate> candidates, TimeSpan? runTime)
        {
            foreach (var name in names)
            {
                var exact = candidates.Select(c => (Candidate: c, Match: MovieTitleMatcher.Match(name, c.Title, c.StudioTitle, c.Performers)))
                                      .Where(c => c.Match.IsExact)
                                      .ToList();

                if (exact.Empty())
                {
                    continue;
                }

                var fitting = exact.Where(c => YearFits(c.Match.Year, c.Candidate.Year)).ToList();
                fitting = Prefer(fitting, c => c.Match.Year.HasValue && c.Match.Year == c.Candidate.Year);
                fitting = Prefer(fitting, c => c.Match.NamesStudio);

                if (fitting.Count > 1 && runTime > TimeSpan.Zero)
                {
                    fitting = Prefer(fitting, c => c.Candidate.Runtime > 0 && RuntimeFits(runTime, c.Candidate.Runtime));
                }

                if (fitting.Count == 1 && IsSure(fitting[0].Candidate, fitting[0].Match, runTime))
                {
                    return new MovieMatch { Match = fitting[0].Candidate, MatchedBy = MovieMatch.ByTitle };
                }

                return new MovieMatch
                {
                    Candidates = fitting.Concat(exact).Select(c => c.Candidate).Distinct().Take(MaximumCandidates).ToList()
                };
            }

            return new MovieMatch
            {
                Candidates = candidates.Select(c => (Candidate: c, Score: names.Any() ? names.Max(n => MovieTitleMatcher.Similarity(n, c.Title, c.StudioTitle)) : 0))
                                       .Where(c => c.Score > 0)
                                       .OrderByDescending(c => c.Score)
                                       .Take(MaximumCandidates)
                                       .Select(c => c.Candidate)
                                       .ToList()
            };
        }

        private static List<(MovieCandidate Candidate, MovieTitleMatch Match)> Prefer(List<(MovieCandidate Candidate, MovieTitleMatch Match)> matches, Func<(MovieCandidate Candidate, MovieTitleMatch Match), bool> predicate)
        {
            var preferred = matches.Where(predicate).ToList();

            return preferred.Any() ? preferred : matches;
        }

        private static bool IsSure(MovieCandidate candidate, MovieTitleMatch match, TimeSpan? runTime)
        {
            if (!RuntimeFits(runTime, candidate.Runtime))
            {
                return false;
            }

            // "Pirates.mp4" can be anything
            return !match.IsSingleWord ||
                   match.NamesStudio ||
                   (match.Year.HasValue && candidate.Year.HasValue) ||
                   (runTime > TimeSpan.Zero && candidate.Runtime > 0);
        }

        // Dates at ThePornDB can be of a re-issue, so the year after or before is fine
        private static bool YearFits(int? nameYear, int? movieYear)
        {
            return nameYear == null || movieYear == null || Math.Abs(nameYear.Value - movieYear.Value) <= 1;
        }

        private static bool RuntimeFits(TimeSpan? runTime, int movieMinutes)
        {
            // ThePornDB often doesn't know the length, then it says nothing
            if (runTime == null || runTime.Value <= TimeSpan.Zero || movieMinutes <= 0)
            {
                return true;
            }

            return Math.Abs(runTime.Value.TotalMinutes - movieMinutes) <= Math.Max(RuntimeMarginMinutes, movieMinutes * RuntimeMargin);
        }

        private List<string> GetNames(string path)
        {
            var names = new List<string>();
            var fileName = Path.GetFileNameWithoutExtension(path);

            if (fileName.IsNullOrWhiteSpace() || MovieRelease.IsSceneName(fileName))
            {
                return names;
            }

            names.Add(fileName);

            var folder = Path.GetDirectoryName(path);
            var folderName = Path.GetFileName(folder);

            // The folder only names the movie when the movie is the only video in it, not when it holds separate scenes or discs
            if (folderName.IsNotNullOrWhiteSpace() && !MovieRelease.IsSceneName(folderName) && CountVideos(folder) == 1)
            {
                names.Add(folderName);
            }

            return names;
        }

        private int CountVideos(string folder)
        {
            if (!_diskProvider.FolderExists(folder))
            {
                return 0;
            }

            return _diskProvider.GetFiles(folder, false).Count(f => MediaFileExtensions.Extensions.Contains(Path.GetExtension(f)));
        }
    }
}

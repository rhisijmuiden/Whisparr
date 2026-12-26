using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Cache;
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

        // Comparing happens for every release and file, taking the title apart only once
        internal MovieWords Words
        {
            get => _words ??= MovieTitleMatcher.PrepareMovie(Title, StudioTitle, Performers);
            set => _words = value;
        }

        private MovieWords _words;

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

        /// <summary>
        /// Video hash at ThePornDB, then the library, then a title search at ThePornDB.
        /// The name of the watch folder itself says nothing about a movie.
        /// </summary>
        MovieMatch MatchAnywhere(string path, string watchFolder);
    }

    public class MovieMatchService : IMovieMatchService
    {
        // The length of a video says it is not this movie when it differs more than both of these
        private const int RuntimeMarginMinutes = 10;
        private const double RuntimeMargin = 0.2;

        // Shorter than this is a scene, or a movie nobody would miss
        private const int MinimumMovieMinutes = 20;

        private const int MaximumCandidates = 5;

        // Every lookup of a scan would run into the same time-out or limit, so stop asking for a while
        private const int FailuresBeforePause = 3;
        private static readonly TimeSpan LookupPause = TimeSpan.FromMinutes(5);

        // Files that stay in a watch folder come back every few hours, new movies don't appear that fast
        private static readonly TimeSpan UnknownLifetime = TimeSpan.FromDays(1);

        // The library is read again for every file, its titles hardly ever change
        private static readonly TimeSpan WordsLifetime = TimeSpan.FromHours(1);

        private readonly IEpisodeService _episodeService;
        private readonly ISeriesService _seriesService;
        private readonly IProvideMovieInfo _movieInfo;
        private readonly IVideoHashService _videoHashService;
        private readonly IVideoFileInfoReader _videoFileInfoReader;
        private readonly IDiskProvider _diskProvider;
        private readonly ICached<string> _unknown;
        private readonly ICached<MovieWords> _words;
        private readonly Logger _logger;

        private readonly object _failureLock = new object();
        private int _failuresInARow;
        private DateTime _pausedUntil;
        private string _lastError;

        public MovieMatchService(IEpisodeService episodeService,
                                 ISeriesService seriesService,
                                 IProvideMovieInfo movieInfo,
                                 IVideoHashService videoHashService,
                                 IVideoFileInfoReader videoFileInfoReader,
                                 IDiskProvider diskProvider,
                                 ICacheManager cacheManager,
                                 Logger logger)
        {
            _episodeService = episodeService;
            _seriesService = seriesService;
            _movieInfo = movieInfo;
            _videoHashService = videoHashService;
            _videoFileInfoReader = videoFileInfoReader;
            _diskProvider = diskProvider;
            _unknown = cacheManager.GetCache<string>(GetType(), "unknownFiles");
            _words = cacheManager.GetRollingCache<MovieWords>(GetType(), "words", WordsLifetime);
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
                         .Select(m => WithWords(new MovieCandidate { Movie = m, Studio = studios[m.SeriesId] }))
                         .ToList();
        }

        private MovieCandidate WithWords(MovieCandidate candidate)
        {
            var key = $"{candidate.Title}|{candidate.StudioTitle}|{string.Join("|", candidate.Performers)}";
            candidate.Words = _words.Get(key, () => MovieTitleMatcher.PrepareMovie(candidate.Title, candidate.StudioTitle, candidate.Performers));

            return candidate;
        }

        public MovieMatch MatchLibrary(string path, List<MovieCandidate> library, TimeSpan? runTime = null)
        {
            return MatchLibrary(GetNames(path), library, runTime);
        }

        private static MovieMatch MatchLibrary(List<MovieName> names, List<MovieCandidate> library, TimeSpan? runTime)
        {
            return FindExact(names, library, runTime) ?? new MovieMatch { Candidates = FindSimilar(names, library) };
        }

        public MovieCandidate MatchRelease(string releaseTitle, List<MovieCandidate> library)
        {
            if (releaseTitle.IsNullOrWhiteSpace() || library.Empty() || MovieRelease.IsSceneName(releaseTitle))
            {
                return null;
            }

            return FindExact(new List<MovieName> { new MovieName(releaseTitle) }, library, null)?.Match;
        }

        public MovieMatch MatchAnywhere(string path, string watchFolder)
        {
            var names = GetNames(path, watchFolder);
            var runTime = _videoFileInfoReader.GetRunTime(path);

            if (names.Empty() || (runTime > TimeSpan.Zero && runTime.Value.TotalMinutes < MinimumMovieMinutes))
            {
                return new MovieMatch();
            }

            var hash = _movieInfo.HasApiKey ? _videoHashService.TryComputeHash(path) : null;
            var unknownKey = $"{hash}|{string.Join("|", names.Select(n => n.Value))}";
            var lookup = new Lookup { IsAllowed = _movieInfo.HasApiKey && _unknown.Find(unknownKey) == null };

            var byHash = hash.IsNullOrWhiteSpace() ? null : Ask(lookup, path, () => MatchByHash(path, hash));

            if (byHash != null)
            {
                return byHash;
            }

            var match = MatchLibrary(names, GetLibrary(), runTime);

            if (match.Match == null)
            {
                var online = Ask(lookup, path, () => MatchOnline(names, runTime));

                if (online?.Match != null)
                {
                    return online;
                }

                if (online != null)
                {
                    match.Candidates = match.Candidates.Concat(online.Candidates)
                                                       .DistinctBy(c => c.Movie?.TvdbId ?? c.Info.TpdbId)
                                                       .Take(MaximumCandidates)
                                                       .ToList();

                    if (match.Candidates.Empty())
                    {
                        _unknown.Set(unknownKey, path, UnknownLifetime);
                    }
                }
            }

            match.LookupError = lookup.Error;

            return match;
        }

        private sealed class Lookup
        {
            public bool IsAllowed { get; set; }
            public string Error { get; set; }
        }

        // One question to ThePornDB. After a failure nothing more is asked for this file, after a few for no file at all.
        private MovieMatch Ask(Lookup lookup, string path, Func<MovieMatch> question)
        {
            if (!lookup.IsAllowed || lookup.Error != null)
            {
                return null;
            }

            lock (_failureLock)
            {
                if (_pausedUntil > DateTime.UtcNow)
                {
                    lookup.Error = _lastError;
                    return null;
                }
            }

            try
            {
                var answer = question();

                lock (_failureLock)
                {
                    _failuresInARow = 0;
                }

                return answer;
            }
            catch (Exception ex)
            {
                _logger.Warn("ThePornDB movie lookup failed for '{0}': {1}", path, ex.Message);
                lookup.Error = ex.Message;

                lock (_failureLock)
                {
                    _lastError = ex.Message;

                    if (++_failuresInARow >= FailuresBeforePause)
                    {
                        _logger.Warn("No movie lookups at ThePornDB for {0} minutes after {1} failures in a row", LookupPause.TotalMinutes, _failuresInARow);
                        _pausedUntil = DateTime.UtcNow.Add(LookupPause);
                        _failuresInARow = 0;
                    }
                }

                return null;
            }
        }

        private MovieMatch MatchByHash(string path, string hash)
        {
            var found = _movieInfo.FindByOsHash(hash);

            // One file is one movie, or a few when ThePornDB has it twice. A long list is not an answer to this question.
            if (found.Empty() || found.Count > MaximumCandidates)
            {
                return null;
            }

            var candidates = found.Select(ToCandidate).ToList();

            _logger.Debug("ThePornDB knows '{0}' by its hash as {1}", path, string.Join(", ", candidates));

            return candidates.Count == 1
                ? new MovieMatch { Match = candidates[0], MatchedBy = MovieMatch.ByHash }
                : new MovieMatch { Candidates = candidates };
        }

        private MovieMatch MatchOnline(List<MovieName> names, TimeSpan? runTime)
        {
            var result = new MovieMatch();

            foreach (var name in names)
            {
                var title = MovieTitleMatcher.GetSearchTitle(name.Value);

                if (title.IsNullOrWhiteSpace())
                {
                    continue;
                }

                var single = new List<MovieName> { name };

                // Shows every movie with this title, so it also tells when there is more than one
                var found = _movieInfo.Search(title).Select(ToCandidate).ToList();
                var match = FindExact(single, found, runTime);

                if (match == null)
                {
                    // The parser of ThePornDB copes with studio names in the title
                    var year = MovieTitleMatcher.GetYear(name.Value);

                    found = found.Concat(_movieInfo.Parse(year.HasValue ? $"{title} {year}" : title).Select(ToCandidate))
                                 .DistinctBy(c => c.Info.TpdbId)
                                 .ToList();

                    match = FindExact(single, found, runTime) ?? new MovieMatch { Candidates = FindSimilar(single, found) };
                }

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

        // Null when no title is in the names. With a result: Match when it is sure, otherwise what it can be.
        private static MovieMatch FindExact(List<MovieName> names, List<MovieCandidate> candidates, TimeSpan? runTime)
        {
            foreach (var name in names)
            {
                var exact = candidates.Select(c => (Candidate: c, Match: MovieTitleMatcher.Match(name.Words, c.Words)))
                                      .Where(c => c.Match.IsExact)
                                      .ToList();

                if (exact.Empty())
                {
                    continue;
                }

                var fitting = exact.Where(c => YearFits(c.Match.Year, c.Candidate.Year)).ToList();
                fitting = Prefer(fitting, c => c.Match.Year.HasValue && c.Match.Year == c.Candidate.Year);
                fitting = Prefer(fitting, c => c.Match.NamesStudio);

                // A movie of unknown length can still be the one, so only a wrong length rules out
                fitting = Prefer(fitting, c => RuntimeFits(runTime, c.Candidate.Runtime));

                if (fitting.Count == 1 && IsSure(fitting[0].Candidate, fitting[0].Match, runTime, name.IsFolder))
                {
                    return new MovieMatch { Match = fitting[0].Candidate, MatchedBy = MovieMatch.ByTitle };
                }

                return new MovieMatch
                {
                    Candidates = fitting.Concat(exact).Select(c => c.Candidate).Distinct().Take(MaximumCandidates).ToList()
                };
            }

            return null;
        }

        private static List<MovieCandidate> FindSimilar(List<MovieName> names, List<MovieCandidate> candidates)
        {
            if (names.Empty())
            {
                return new List<MovieCandidate>();
            }

            return candidates.Select(c => (Candidate: c, Score: names.Max(n => MovieTitleMatcher.Similarity(n.Words, c.Words))))
                             .Where(c => c.Score > 0)
                             .OrderByDescending(c => c.Score)
                             .Take(MaximumCandidates)
                             .Select(c => c.Candidate)
                             .ToList();
        }

        private static List<(MovieCandidate Candidate, MovieTitleMatch Match)> Prefer(List<(MovieCandidate Candidate, MovieTitleMatch Match)> matches, Func<(MovieCandidate Candidate, MovieTitleMatch Match), bool> predicate)
        {
            var preferred = matches.Where(predicate).ToList();

            return preferred.Any() ? preferred : matches;
        }

        private static bool IsSure(MovieCandidate candidate, MovieTitleMatch match, TimeSpan? runTime, bool isFolder)
        {
            if (!RuntimeFits(runTime, candidate.Runtime))
            {
                return false;
            }

            if (runTime > TimeSpan.Zero && candidate.Runtime > 0 && !(isFolder && match.IsSingleWord))
            {
                return true;
            }

            // "Title - Performer" of unknown length is most likely one scene of the movie
            if (match.NamesPerformer)
            {
                return false;
            }

            // "Pirates.mp4" can be anything, and so can a file in a folder that happens to be called like a movie
            return (!match.IsSingleWord && !isFolder) ||
                   match.NamesStudio ||
                   (match.Year.HasValue && candidate.Year.HasValue);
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

        private List<MovieName> GetNames(string path, string watchFolder = null)
        {
            var names = new List<MovieName>();
            var fileName = Path.GetFileNameWithoutExtension(path);

            if (fileName.IsNullOrWhiteSpace() || MovieRelease.IsSceneName(fileName))
            {
                return names;
            }

            names.Add(new MovieName(fileName));

            var folder = Path.GetDirectoryName(path);
            var folderName = watchFolder != null && watchFolder.PathEquals(folder) ? null : Path.GetFileName(folder);

            // The folder only names the movie when the movie is the only video in it, not when it holds separate scenes or discs
            if (folderName.IsNotNullOrWhiteSpace() && !MovieRelease.IsSceneName(folderName) && CountVideos(folder) == 1)
            {
                names.Add(new MovieName(folderName, true));
            }

            return names;
        }

        private sealed class MovieName
        {
            public MovieName(string value, bool isFolder = false)
            {
                Value = value;
                IsFolder = isFolder;
                Words = MovieTitleMatcher.PrepareName(value);
            }

            public string Value { get; }
            public bool IsFolder { get; }
            public MovieWords Words { get; }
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

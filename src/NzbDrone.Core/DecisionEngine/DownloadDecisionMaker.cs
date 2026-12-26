using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.Download.Aggregation;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.DecisionEngine
{
    public interface IMakeDownloadDecision
    {
        List<DownloadDecision> GetRssDecision(List<ReleaseInfo> reports, bool pushedRelease = false);
        List<DownloadDecision> GetSearchDecision(List<ReleaseInfo> reports, SearchCriteriaBase searchCriteriaBase);
    }

    public class DownloadDecisionMaker : IMakeDownloadDecision
    {
        private readonly IEnumerable<IDownloadDecisionEngineSpecification> _specifications;
        private readonly IParsingService _parsingService;
        private readonly ICustomFormatCalculationService _formatCalculator;
        private readonly IRemoteEpisodeAggregationService _aggregationService;
        private readonly IMovieMatchService _movieMatchService;
        private readonly Logger _logger;

        public DownloadDecisionMaker(IEnumerable<IDownloadDecisionEngineSpecification> specifications,
                                     IParsingService parsingService,
                                     ICustomFormatCalculationService formatService,
                                     IRemoteEpisodeAggregationService aggregationService,
                                     IMovieMatchService movieMatchService,
                                     Logger logger)
        {
            _specifications = specifications;
            _parsingService = parsingService;
            _formatCalculator = formatService;
            _aggregationService = aggregationService;
            _movieMatchService = movieMatchService;
            _logger = logger;
        }

        public List<DownloadDecision> GetRssDecision(List<ReleaseInfo> reports, bool pushedRelease = false)
        {
            return GetDecisions(reports, pushedRelease).ToList();
        }

        public List<DownloadDecision> GetSearchDecision(List<ReleaseInfo> reports, SearchCriteriaBase searchCriteriaBase)
        {
            return GetDecisions(reports, false, searchCriteriaBase).ToList();
        }

        private IEnumerable<DownloadDecision> GetDecisions(List<ReleaseInfo> reports, bool pushedRelease, SearchCriteriaBase searchCriteria = null)
        {
            if (reports.Any())
            {
                _logger.ProgressInfo("Processing {0} releases", reports.Count);
            }
            else
            {
                _logger.ProgressInfo("No results found");
            }

            var reportNumber = 1;
            List<MovieCandidate> movies = null;

            foreach (var report in reports)
            {
                DownloadDecision decision = null;
                _logger.ProgressTrace("Processing release {0}/{1}", reportNumber, reports.Count);
                _logger.Debug("Processing release '{0}' from '{1}'", report.Title, report.Indexer);

                try
                {
                    decision = searchCriteria switch
                    {
                        SiteRipSearchCriteria siteRipCriteria => GetSiteRipDecision(report, siteRipCriteria, pushedRelease),
                        MovieSearchCriteria movieCriteria => GetMovieSearchDecision(report, movieCriteria, pushedRelease),
                        _ => GetParsedDecision(report, pushedRelease, searchCriteria)
                    };

                    if (searchCriteria == null && IsUnknown(decision))
                    {
                        // No scene of the library, but it can be a movie of the library
                        movies ??= _movieMatchService.GetLibrary() ?? new List<MovieCandidate>();
                        var movie = _movieMatchService.MatchRelease(report.Title, movies);

                        if (movie != null)
                        {
                            decision = GetMovieDecision(report, movie.Movie, movie.Studio, null, pushedRelease);
                        }
                    }
                }
                catch (Exception e)
                {
                    _logger.Error(e, "Couldn't process release.");

                    var remoteEpisode = new RemoteEpisode { Release = report, ReleaseSource = GetReleaseSource(pushedRelease, searchCriteria) };

                    decision = new DownloadDecision(remoteEpisode, new DownloadRejection(DownloadRejectionReason.Error, "Unexpected error processing release"));
                }

                reportNumber++;

                if (decision != null)
                {
                    if (decision.Rejections.Any())
                    {
                        _logger.Debug("Release '{0}' from '{1}' rejected for the following reasons: {2}", report.Title, report.Indexer, string.Join(", ", decision.Rejections));
                    }
                    else
                    {
                        _logger.Debug("Release '{0}' from '{1}' accepted", report.Title, report.Indexer);
                    }

                    yield return decision;
                }
            }
        }

        private DownloadDecision GetParsedDecision(ReleaseInfo report, bool pushedRelease, SearchCriteriaBase searchCriteria)
        {
            DownloadDecision decision = null;

            var parsedEpisodeInfo = Parser.Parser.ParseTitle(report.Title);

            // Try to extract external ID from the release title
            var releaseExternalId = Parser.Parser.ParseExternalId(report.Title);

            // If ParseTitle failed but we have an external ID, create a basic ParsedEpisodeInfo
            if (parsedEpisodeInfo == null && !releaseExternalId.IsNullOrWhiteSpace())
            {
                parsedEpisodeInfo = new ParsedEpisodeInfo
                {
                    ReleaseTitle = report.Title,
                    Languages = LanguageParser.ParseLanguages(report.Title),
                    Quality = QualityParser.ParseQuality(report.Title)
                };
            }

            // Store the external ID if we have parsedEpisodeInfo
            if (parsedEpisodeInfo != null)
            {
                parsedEpisodeInfo.ExternalId = releaseExternalId;
            }

            // Try to map if we have a series title OR an external ID
            if (parsedEpisodeInfo != null && (!parsedEpisodeInfo.SeriesTitle.IsNullOrWhiteSpace() || !releaseExternalId.IsNullOrWhiteSpace()))
            {
                var remoteEpisode = _parsingService.Map(parsedEpisodeInfo, report.TvdbId, searchCriteria);
                remoteEpisode.Release = report;
                remoteEpisode.ReleaseSource = GetReleaseSource(pushedRelease, searchCriteria);

                if (remoteEpisode.Series == null)
                {
                    decision = new DownloadDecision(remoteEpisode, new DownloadRejection(DownloadRejectionReason.UnknownSeries, "Unknown Series"));
                }
                else if (remoteEpisode.Episodes.Empty())
                {
                    decision = new DownloadDecision(remoteEpisode, new DownloadRejection(DownloadRejectionReason.UnknownEpisode, "Unable to identify correct episode(s) using release name and scene mappings"));
                }
                else
                {
                    _aggregationService.Augment(remoteEpisode);

                    remoteEpisode.CustomFormats = _formatCalculator.ParseCustomFormat(remoteEpisode, remoteEpisode.Release.Size);
                    remoteEpisode.CustomFormatScore = remoteEpisode?.Series?.QualityProfile?.Value.CalculateCustomFormatScore(remoteEpisode.CustomFormats) ?? 0;

                    _logger.Trace("Custom Format Score of '{0}' [{1}] calculated for '{2}'", remoteEpisode.CustomFormatScore, remoteEpisode.CustomFormats?.ConcatToString(), report.Title);

                    remoteEpisode.DownloadAllowed = remoteEpisode.Episodes.Any();
                    decision = GetDecisionForReport(remoteEpisode, new ReleaseDecisionInformation(pushedRelease, searchCriteria));
                }
            }
            else
            {
                // Neither title parsing nor external ID available
                var remoteEpisode = new RemoteEpisode
                {
                    Release = report,
                    ReleaseSource = GetReleaseSource(pushedRelease, searchCriteria),
                    ParsedEpisodeInfo = parsedEpisodeInfo ?? new ParsedEpisodeInfo
                    {
                        ReleaseTitle = report.Title,
                        Languages = LanguageParser.ParseLanguages(report.Title),
                        Quality = QualityParser.ParseQuality(report.Title)
                    },
                    Languages = parsedEpisodeInfo?.Languages ?? LanguageParser.ParseLanguages(report.Title)
                };

                decision = new DownloadDecision(remoteEpisode, new DownloadRejection(DownloadRejectionReason.UnableToParse, "Unable to parse release"));
            }

            return decision;
        }

        private static bool IsUnknown(DownloadDecision decision)
        {
            return decision != null && decision.Rejections.Any(r => r.Reason is DownloadRejectionReason.UnknownSeries or
                                                                               DownloadRejectionReason.UnknownEpisode or
                                                                               DownloadRejectionReason.UnableToParse);
        }

        private DownloadDecision GetMovieSearchDecision(ReleaseInfo report, MovieSearchCriteria searchCriteria, bool pushedRelease)
        {
            var movie = searchCriteria.Movie;
            var match = _movieMatchService.MatchRelease(report.Title, new List<MovieCandidate> { new MovieCandidate { Movie = movie, Studio = searchCriteria.Series } });

            if (match == null)
            {
                var info = MovieRelease.CreateInfo(report.Title, movie, searchCriteria.Series);
                info.MovieTpdbId = null;

                var remoteEpisode = new RemoteEpisode
                {
                    Release = report,
                    ReleaseSource = GetReleaseSource(pushedRelease, searchCriteria),
                    ParsedEpisodeInfo = info,
                    Languages = info.Languages,
                    Series = searchCriteria.Series,
                    Episodes = new List<Episode>()
                };

                return new DownloadDecision(remoteEpisode, new DownloadRejection(DownloadRejectionReason.UnknownEpisode, $"The name of this release is not (clearly) the movie {movie.Title}"));
            }

            return GetMovieDecision(report, movie, searchCriteria.Series, searchCriteria, pushedRelease);
        }

        private DownloadDecision GetMovieDecision(ReleaseInfo report, Episode movie, Series studio, SearchCriteriaBase searchCriteria, bool pushedRelease)
        {
            var parsedEpisodeInfo = MovieRelease.CreateInfo(report.Title, movie, studio);

            var remoteEpisode = new RemoteEpisode
            {
                Release = report,
                ReleaseSource = GetReleaseSource(pushedRelease, searchCriteria),
                ParsedEpisodeInfo = parsedEpisodeInfo,
                Languages = parsedEpisodeInfo.Languages,
                Series = studio,
                SeriesMatchType = SeriesMatchType.Title,
                Episodes = new List<Episode> { movie },
                EpisodeRequested = searchCriteria != null
            };

            _aggregationService.Augment(remoteEpisode);

            remoteEpisode.CustomFormats = _formatCalculator.ParseCustomFormat(remoteEpisode, remoteEpisode.Release.Size);
            remoteEpisode.CustomFormatScore = remoteEpisode.Series.QualityProfile?.Value.CalculateCustomFormatScore(remoteEpisode.CustomFormats) ?? 0;
            remoteEpisode.DownloadAllowed = true;

            return GetDecisionForReport(remoteEpisode, new ReleaseDecisionInformation(pushedRelease, searchCriteria));
        }

        private DownloadDecision GetSiteRipDecision(ReleaseInfo report, SiteRipSearchCriteria searchCriteria, bool pushedRelease)
        {
            var parsedEpisodeInfo = new ParsedEpisodeInfo
            {
                ReleaseTitle = report.Title,
                SeriesTitle = searchCriteria.Series.Title,
                Languages = LanguageParser.ParseLanguages(report.Title),
                Quality = QualityParser.ParseQuality(report.Title),
                ReleaseGroup = Parser.Parser.ParseReleaseGroup(report.Title)
            };

            var remoteEpisode = new RemoteEpisode
            {
                Release = report,
                ReleaseSource = GetReleaseSource(pushedRelease, searchCriteria),
                ParsedEpisodeInfo = parsedEpisodeInfo,
                Languages = parsedEpisodeInfo.Languages,
                Series = searchCriteria.Series,
                Episodes = new List<Episode>()
            };

            if (!searchCriteria.IsSiteRipFor(report.Title))
            {
                return new DownloadDecision(remoteEpisode, new DownloadRejection(DownloadRejectionReason.UnknownSeries, $"Not a site rip of {searchCriteria.Series.Title}"));
            }

            // A site rip covers the whole site, so it maps to every episode, just like a season pack maps to the season.
            remoteEpisode.Episodes = searchCriteria.Episodes.ToList();

            if (remoteEpisode.Episodes.Empty())
            {
                return new DownloadDecision(remoteEpisode, new DownloadRejection(DownloadRejectionReason.UnknownEpisode, "Site has no episodes to map the site rip to"));
            }

            _aggregationService.Augment(remoteEpisode);

            remoteEpisode.CustomFormats = _formatCalculator.ParseCustomFormat(remoteEpisode, remoteEpisode.Release.Size);
            remoteEpisode.CustomFormatScore = remoteEpisode.Series.QualityProfile?.Value.CalculateCustomFormatScore(remoteEpisode.CustomFormats) ?? 0;
            remoteEpisode.DownloadAllowed = true;

            return GetDecisionForReport(remoteEpisode, new ReleaseDecisionInformation(pushedRelease, searchCriteria));
        }

        private DownloadDecision GetDecisionForReport(RemoteEpisode remoteEpisode, ReleaseDecisionInformation information)
        {
            var reasons = Array.Empty<DownloadRejection>();

            foreach (var specifications in _specifications.GroupBy(v => v.Priority).OrderBy(v => v.Key))
            {
                reasons = specifications.Select(c => EvaluateSpec(c, remoteEpisode, information))
                                        .Where(c => c != null)
                                        .ToArray();

                if (reasons.Any())
                {
                    break;
                }
            }

            return new DownloadDecision(remoteEpisode, reasons.ToArray());
        }

        private DownloadRejection EvaluateSpec(IDownloadDecisionEngineSpecification spec, RemoteEpisode remoteEpisode, ReleaseDecisionInformation information)
        {
            try
            {
                var result = spec.IsSatisfiedBy(remoteEpisode, information);

                if (!result.Accepted)
                {
                    return new DownloadRejection(result.Reason, result.Message, spec.Type);
                }
            }
            catch (Exception e)
            {
                e.Data.Add("report", remoteEpisode.Release.ToJson());
                e.Data.Add("parsed", remoteEpisode.ParsedEpisodeInfo.ToJson());
                _logger.Error(e, "Couldn't evaluate decision on {0}", remoteEpisode.Release.Title);
                return new DownloadRejection(DownloadRejectionReason.DecisionError, $"{spec.GetType().Name}: {e.Message}");
            }

            return null;
        }

        private ReleaseSourceType GetReleaseSource(bool pushedRelease, SearchCriteriaBase searchCriteria = null)
        {
            if (searchCriteria == null)
            {
                return pushedRelease ? ReleaseSourceType.ReleasePush : ReleaseSourceType.Rss;
            }

            if (searchCriteria.InteractiveSearch)
            {
                return ReleaseSourceType.InteractiveSearch;
            }
            else if (searchCriteria.UserInvokedSearch)
            {
                return ReleaseSourceType.UserInvokedSearch;
            }
            else
            {
                return ReleaseSourceType.Search;
            }
        }
    }
}

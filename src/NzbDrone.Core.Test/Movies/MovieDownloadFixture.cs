using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.DecisionEngine.Specifications.RssSync;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.History;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Indexers.Newznab;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.Movies
{
    public static class MovieTestData
    {
        public static Series Studio()
        {
            return new Series { Id = 5, TvdbId = 9, Title = "Studio Name", MoviesOnly = true, Monitored = false };
        }

        public static Episode Movie()
        {
            return new Episode { Id = 1, SeriesId = 5, TvdbId = 77, ItemType = EpisodeItemType.Movie, Title = "Foo Bar 2", SeasonNumber = 2011, AirDate = "2011-05-04", Monitored = true };
        }
    }

    [TestFixture]
    public class MovieDownloadDecisionFixture : CoreTest<DownloadDecisionMaker>
    {
        private MovieCandidate _candidate;

        [SetUp]
        public void Setup()
        {
            _candidate = new MovieCandidate { Movie = MovieTestData.Movie(), Studio = MovieTestData.Studio() };

            var pass = new Mock<IDownloadDecisionEngineSpecification>();
            pass.Setup(s => s.IsSatisfiedBy(It.IsAny<RemoteEpisode>(), It.IsAny<ReleaseDecisionInformation>())).Returns(DownloadSpecDecision.Accept);

            Mocker.SetConstant<IEnumerable<IDownloadDecisionEngineSpecification>>(new[] { pass.Object, Mocker.Resolve<MonitoredEpisodeSpecification>() });
            Mocker.SetConstant<IMovieMatchService>(Mocker.Resolve<MovieMatchService>());
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetMovies()).Returns(new List<Episode> { _candidate.Movie });
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(It.IsAny<IEnumerable<int>>())).Returns(new List<Series> { _candidate.Studio });
            Mocker.GetMock<IParsingService>().Setup(s => s.Map(It.IsAny<ParsedEpisodeInfo>(), It.IsAny<int>(), It.IsAny<SearchCriteriaBase>())).Returns(new RemoteEpisode());
        }

        private static List<ReleaseInfo> Release(string title)
        {
            return new List<ReleaseInfo> { new ReleaseInfo { Title = title } };
        }

        private MovieSearchCriteria Search()
        {
            return new MovieSearchCriteria { Series = _candidate.Studio, Episodes = new List<Episode> { _candidate.Movie } };
        }

        [Test]
        public void should_grab_a_monitored_movie_from_rss()
        {
            var decision = Subject.GetRssDecision(Release("Foo.Bar.2.2011.XXX.1080p.WEB-DL.H264-GRP")).Single();

            decision.Approved.Should().BeTrue();
            decision.RemoteEpisode.Episodes.Should().Equal(_candidate.Movie);
            decision.RemoteEpisode.Series.Should().Be(_candidate.Studio);
            decision.RemoteEpisode.ParsedEpisodeInfo.MovieTpdbId.Should().Be(77);
            decision.RemoteEpisode.ParsedEpisodeInfo.Quality.Quality.Resolution.Should().Be(1080);
        }

        [Test]
        public void should_not_grab_an_unmonitored_movie_from_rss()
        {
            _candidate.Movie.Monitored = false;

            Subject.GetRssDecision(Release("Foo.Bar.2.2011.XXX.1080p.WEB-DL.H264-GRP")).Single().Approved.Should().BeFalse();
        }

        [TestCase("Foo.Bar.2011.XXX.1080p.WEB-DL.H264-GRP")]
        [TestCase("Foo.Bar.3.2011.XXX.1080p.WEB-DL.H264-GRP")]
        public void should_not_grab_another_volume(string title)
        {
            Subject.GetRssDecision(Release(title)).Where(d => d.Approved).Should().BeEmpty();
            Subject.GetSearchDecision(Release(title), Search()).Single().Approved.Should().BeFalse();
        }

        [Test]
        public void should_accept_the_searched_movie()
        {
            var decision = Subject.GetSearchDecision(Release("Foo.Bar.2.2011.XXX.1080p.WEB-DL.H264-GRP"), Search()).Single();

            decision.Approved.Should().BeTrue();
            decision.RemoteEpisode.Episodes.Should().Equal(_candidate.Movie);
            decision.RemoteEpisode.EpisodeRequested.Should().BeTrue();
        }
    }

    [TestFixture]
    public class MovieSearchFixture : CoreTest<ReleaseSearchService>
    {
        [Test]
        public async Task should_search_for_the_movie_title_instead_of_studio_and_date()
        {
            MovieSearchCriteria criteria = null;
            var indexer = Mocker.GetMock<IIndexer>();
            indexer.SetupGet(s => s.Definition).Returns(new IndexerDefinition { Id = 1 });
            indexer.Setup(s => s.Fetch(It.IsAny<MovieSearchCriteria>())).Callback<MovieSearchCriteria>(c => criteria = c).ReturnsAsync(new List<ReleaseInfo>());

            Mocker.GetMock<IIndexerFactory>().Setup(s => s.AutomaticSearchEnabled(true)).Returns(new List<IIndexer> { indexer.Object });
            Mocker.GetMock<IMakeDownloadDecision>().Setup(s => s.GetSearchDecision(It.IsAny<List<ReleaseInfo>>(), It.IsAny<SearchCriteriaBase>())).Returns(new List<DownloadDecision>());
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(5)).Returns(MovieTestData.Studio());

            await Subject.EpisodeSearch(MovieTestData.Movie(), true, false);

            criteria.GetSearchTerms().Should().Equal("Foo Bar 2 2011", "Foo Bar 2");
            indexer.Verify(s => s.Fetch(It.IsAny<SingleEpisodeSearchCriteria>()), Times.Never());
            indexer.Verify(s => s.Fetch(It.IsAny<SeasonSearchCriteria>()), Times.Never());
        }

        [TestCase(null)]
        [TestCase("")]
        public async Task should_not_crash_on_a_scene_without_a_date(string airDate)
        {
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(5)).Returns(MovieTestData.Studio());

            var decisions = await Subject.EpisodeSearch(new Episode { SeriesId = 5, Title = "Scene", AirDate = airDate, Actors = new List<Actor>() }, true, false);

            decisions.Should().BeEmpty();
        }

        [TestCase("It's Foo & Bar!", 2011, "Its Foo and Bar 2011", "Its Foo and Bar")]
        [TestCase("Foo", 1, "Foo", null)]
        [TestCase("???", 2011, null, null)]
        public void should_make_plain_search_terms(string title, int season, string first, string second)
        {
            var criteria = new MovieSearchCriteria { Series = MovieTestData.Studio(), Episodes = new List<Episode> { new Episode { Title = title, SeasonNumber = season, ItemType = EpisodeItemType.Movie } } };

            criteria.GetSearchTerms().Should().Equal(new[] { first, second }.Where(t => t != null));
        }
    }

    [TestFixture]
    public class MovieNewznabFixture : CoreTest<NewznabRequestGenerator>
    {
        [Test]
        public void should_query_title_and_year_first_and_then_the_title()
        {
            Subject.Definition = new IndexerDefinition { Name = "Newznab" };
            Subject.Settings = new NewznabSettings { BaseUrl = "http://127.0.0.1:1234/", Categories = new[] { 1, 2 } };
            Mocker.GetMock<INewznabCapabilitiesProvider>().Setup(s => s.GetCapabilities(It.IsAny<NewznabSettings>())).Returns(new NewznabCapabilities());

            var requests = Subject.GetSearchRequests(new MovieSearchCriteria { Series = MovieTestData.Studio(), Episodes = new List<Episode> { MovieTestData.Movie() } });
            var urls = requests.GetAllTiers().Select(t => t.First().Url.FullUri).ToList();

            urls.Should().HaveCount(2);
            urls.Should().OnlyContain(u => u.Contains("t=search") && u.Contains("cat=1,2"));
            urls[0].Should().Contain("q=Foo%20Bar%202%202011");
            urls[1].Should().EndWith("q=Foo%20Bar%202");
        }
    }

    [TestFixture]
    public class MovieTrackedDownloadFixture : CoreTest<TrackedDownloadService>
    {
        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodes(It.IsAny<IEnumerable<int>>())).Returns(new List<Episode> { MovieTestData.Movie() });
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(5)).Returns(MovieTestData.Studio());
            Mocker.GetMock<IHistoryService>().Setup(s => s.FindByDownloadId(It.IsAny<string>())).Returns(new List<EpisodeHistory>());

            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.Map(It.Is<ParsedEpisodeInfo>(i => i.MovieTpdbId == 77), It.IsAny<int>(), It.IsAny<SearchCriteriaBase>()))
                  .Returns<ParsedEpisodeInfo, int, SearchCriteriaBase>((i, t, c) => Mapped(i));
            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.Map(It.Is<ParsedEpisodeInfo>(i => i.MovieTpdbId == 77), It.IsAny<int>(), It.IsAny<IEnumerable<int>>()))
                  .Returns<ParsedEpisodeInfo, int, IEnumerable<int>>((i, s, e) => Mapped(i));
        }

        private static RemoteEpisode Mapped(ParsedEpisodeInfo info)
        {
            return new RemoteEpisode { ParsedEpisodeInfo = info, Series = MovieTestData.Studio(), Episodes = new List<Episode> { MovieTestData.Movie() } };
        }

        private TrackedDownload Track(string title)
        {
            return Subject.TrackDownload(new DownloadClientDefinition { Id = 1, Protocol = DownloadProtocol.Usenet }, new DownloadClientItem
            {
                Title = title,
                DownloadId = "35238",
                DownloadClientInfo = new DownloadClientItemClientInfo { Protocol = DownloadProtocol.Usenet, Id = 1 }
            });
        }

        [Test]
        public void should_know_a_grabbed_movie_whatever_the_download_is_called()
        {
            Mocker.GetMock<IHistoryService>()
                  .Setup(s => s.FindByDownloadId("35238"))
                  .Returns(new List<EpisodeHistory> { new EpisodeHistory { DownloadId = "35238", SourceTitle = "Foo.Bar.2.2011.1080p", SeriesId = 5, EpisodeId = 1, EventType = EpisodeHistoryEventType.Grabbed } });

            Track("a1b2c3").RemoteEpisode.Episodes.Single().Id.Should().Be(1);
        }

        [Test]
        public void should_match_a_download_that_was_not_grabbed_here_by_title()
        {
            var candidate = new MovieCandidate { Movie = MovieTestData.Movie(), Studio = MovieTestData.Studio() };
            Mocker.GetMock<IMovieMatchService>().Setup(s => s.GetLibrary()).Returns(new List<MovieCandidate> { candidate });
            Mocker.GetMock<IMovieMatchService>().Setup(s => s.MatchRelease("Foo.Bar.2.2011.1080p", It.IsAny<List<MovieCandidate>>())).Returns(candidate);

            Track("Foo.Bar.2.2011.1080p").RemoteEpisode.Episodes.Single().Id.Should().Be(1);
        }
    }

    [TestFixture]
    public class MovieParsingServiceFixture : CoreTest<ParsingService>
    {
        [Test]
        public void should_map_a_matched_movie_by_its_id()
        {
            Mocker.GetMock<IEpisodeService>().Setup(s => s.FindMovie(77)).Returns(MovieTestData.Movie());
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(5)).Returns(MovieTestData.Studio());

            var info = MovieRelease.CreateInfo("Foo.Bar.2.2011.1080p", MovieTestData.Movie(), MovieTestData.Studio());
            var result = Subject.Map(info, 0);

            result.Series.Id.Should().Be(5);
            result.Episodes.Single().Id.Should().Be(1);
        }

        [Test]
        public void should_not_map_a_movie_that_was_removed()
        {
            var info = MovieRelease.CreateInfo("Foo.Bar.2.2011.1080p", MovieTestData.Movie(), MovieTestData.Studio());

            var result = Subject.Map(info, 0);

            result.Series.Should().BeNull();
            result.Episodes.Should().BeNullOrEmpty();
        }

        [Test]
        public void should_not_find_a_movie_for_a_scene_of_the_same_day()
        {
            var studio = MovieTestData.Studio();
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(5)).Returns(new List<Episode> { MovieTestData.Movie() });

            Subject.GetEpisodes(new ParsedEpisodeInfo { SeriesTitle = "Studio Name", AirDate = "2011-05-04" }, studio, true, new SingleEpisodeSearchCriteria { Series = studio, Episodes = new List<Episode> { MovieTestData.Movie() } })
                   .Should().BeEmpty();
        }
    }
}

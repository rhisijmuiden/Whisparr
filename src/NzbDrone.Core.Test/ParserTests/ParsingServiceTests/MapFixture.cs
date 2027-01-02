using System;
using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Performers;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.ParserTests.ParsingServiceTests
{
    [TestFixture]
    public class MapFixture : TestBase<ParsingService>
    {
        private Series _series;
        private List<Episode> _episodes;
        private ParsedEpisodeInfo _parsedEpisodeInfo;
        private SingleEpisodeSearchCriteria _singleEpisodeSearchCriteria;

        [SetUp]
        public void Setup()
        {
            _series = Builder<Series>.CreateNew()
                .With(s => s.Title = "30 Stone")
                .With(s => s.CleanTitle = "stone")
                .Build();

            _episodes = Builder<Episode>.CreateListOfSize(1)
                                        .All()
                                        .With(e => e.AirDate = DateTime.Today.ToString(Episode.AIR_DATE_FORMAT))
                                        .Build()
                                        .ToList();

            _parsedEpisodeInfo = new ParsedEpisodeInfo
            {
                SeriesTitle = _series.Title,
                SeriesTitleInfo = new SeriesTitleInfo(),
                Languages = new List<Language> { Language.English }
            };

            _singleEpisodeSearchCriteria = new SingleEpisodeSearchCriteria
            {
                Series = _series,
                Episodes = _episodes
            };
        }

        private void GivenMatchBySeriesTitle()
        {
            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.FindByTitle(It.IsAny<string>()))
                  .Returns(_series);
        }

        private void GivenMatchByTvdbId()
        {
            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.FindByTvdbId(It.IsAny<int>()))
                  .Returns(_series);
        }

        private void GivenParseResultSeriesDoesntMatchSearchCriteria()
        {
            _parsedEpisodeInfo.SeriesTitle = "Another Name";
        }

        [Test]
        public void should_lookup_series_by_name()
        {
            GivenMatchBySeriesTitle();

            Subject.Map(_parsedEpisodeInfo, _series.TvdbId);

            Mocker.GetMock<ISeriesService>()
                  .Verify(v => v.FindByTitle(It.IsAny<string>()), Times.Once());
        }

        [Test]
        public void should_use_tvdbid_when_series_title_lookup_fails()
        {
            GivenMatchByTvdbId();

            Subject.Map(_parsedEpisodeInfo, _series.TvdbId);

            Mocker.GetMock<ISeriesService>()
                  .Verify(v => v.FindByTvdbId(It.IsAny<int>()), Times.Once());
        }

        [Test]
        public void should_use_search_criteria_series_title()
        {
            GivenMatchBySeriesTitle();

            Subject.Map(_parsedEpisodeInfo, _series.TvdbId, _singleEpisodeSearchCriteria);

            Mocker.GetMock<ISeriesService>()
                  .Verify(v => v.FindByTitle(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_FindByTitle_when_search_criteria_matching_fails()
        {
            GivenParseResultSeriesDoesntMatchSearchCriteria();

            Subject.Map(_parsedEpisodeInfo, 10, _singleEpisodeSearchCriteria);

            Mocker.GetMock<ISeriesService>()
                  .Verify(v => v.FindByTitle(It.IsAny<string>()), Times.Once());
        }

        [Test]
        public void should_FindByTitle_using_year_when_FindByTitle_matching_fails()
        {
            GivenParseResultSeriesDoesntMatchSearchCriteria();

            _parsedEpisodeInfo.SeriesTitleInfo = new SeriesTitleInfo
            {
                Title = "Series Title 2017",
                TitleWithoutYear = "Series Title",
                Year = 2017
            };

            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.FindByTitle(_parsedEpisodeInfo.SeriesTitleInfo.TitleWithoutYear, _parsedEpisodeInfo.SeriesTitleInfo.Year))
                  .Returns(_series);

            Subject.Map(_parsedEpisodeInfo, 10, _singleEpisodeSearchCriteria);

            Mocker.GetMock<ISeriesService>()
                  .Verify(v => v.FindByTitle(It.IsAny<string>(), It.IsAny<int>()), Times.Once());
        }

        [Test]
        public void should_FindByTvdbId_when_search_criteria_and_FindByTitle_matching_fails()
        {
            GivenParseResultSeriesDoesntMatchSearchCriteria();

            Subject.Map(_parsedEpisodeInfo, 10, _singleEpisodeSearchCriteria);

            Mocker.GetMock<ISeriesService>()
                  .Verify(v => v.FindByTvdbId(It.IsAny<int>()), Times.Once());
        }

        [Test]
        public void should_use_tvrageid_match_from_search_criteria_when_title_match_fails()
        {
            GivenParseResultSeriesDoesntMatchSearchCriteria();

            Subject.Map(_parsedEpisodeInfo, _series.TvdbId, _singleEpisodeSearchCriteria);

            Mocker.GetMock<ISeriesService>()
                  .Verify(v => v.FindByTitle(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_use_year_when_looking_up_by_all_titles_in_release_title()
        {
            var alias = "Series Alias";
            var title = "Series Title";

            _parsedEpisodeInfo.SeriesTitle = $"Series Title AKA Series Alias {_series.Year}";
            _parsedEpisodeInfo.SeriesTitleInfo.AllTitles = new[]
            {
                title,
                alias
            };
            _parsedEpisodeInfo.SeriesTitleInfo.Year = _series.Year;

            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.FindByTitle(title, _series.Year))
                  .Returns(_series);

            var result = Subject.Map(_parsedEpisodeInfo, 0);

            result.Series.Should().Be(_series);
        }

        [Test]
        public void should_use_title_with_year_when_looking_up_by_all_titles_in_release_title()
        {
            var alias = "Series Alias";
            var title = "Series Title";

            _parsedEpisodeInfo.SeriesTitle = $"Series Title AKA Series Alias {_series.Year}";
            _parsedEpisodeInfo.SeriesTitleInfo.AllTitles = new[]
            {
                title,
                alias
            };
            _parsedEpisodeInfo.SeriesTitleInfo.Year = _series.Year;

            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.FindByTitle($"{title} {_series.Year}"))
                  .Returns(_series);

            var result = Subject.Map(_parsedEpisodeInfo, 0);

            result.Series.Should().Be(_series);
        }

        private Series GivenPerformerFolder(bool wanted)
        {
            var folder = new Series { Id = 50, Title = "Jane Doe", CleanTitle = "janedoe", PerformerId = "jane-id" };

            Mocker.GetMock<IPerformerSceneService>()
                  .Setup(s => s.FindPerformer(It.IsAny<ParsedEpisodeInfo>(), It.Is<bool>(w => wanted || !w)))
                  .Returns(folder);

            return folder;
        }

        private void GivenPerformerScene(Series folder)
        {
            _parsedEpisodeInfo.AirDate = "2024-05-01";
            _parsedEpisodeInfo.ReleaseTokens = "Jane Doe Summer Rain";

            Mocker.GetMock<IEpisodeService>()
                  .Setup(s => s.FindEpisodes(folder.Id, "2024-05-01"))
                  .Returns(new List<Episode>
                  {
                      new Episode { Id = 7, SeriesId = folder.Id, SiteId = 3, SiteTitle = _series.Title, Title = "Summer Rain", AirDate = "2024-05-01" }
                  });
        }

        [Test]
        public void should_prefer_folder_of_performer_over_site()
        {
            GivenMatchBySeriesTitle();
            var folder = GivenPerformerFolder(true);
            GivenPerformerScene(folder);

            var result = Subject.Map(_parsedEpisodeInfo, 0);

            result.Series.Should().Be(folder);
            result.Episodes.Single().Id.Should().Be(7);
        }

        [Test]
        public void should_prefer_site_over_folder_where_the_scene_is_not_wanted()
        {
            GivenMatchBySeriesTitle();
            GivenPerformerFolder(false);

            Subject.Map(_parsedEpisodeInfo, 0).Series.Should().Be(_series);
        }

        [Test]
        public void should_use_folder_of_performer_when_site_is_not_in_library()
        {
            var folder = GivenPerformerFolder(false);

            Subject.Map(_parsedEpisodeInfo, 0).Series.Should().Be(folder);
        }

        [Test]
        public void should_match_release_with_site_name_when_searching_for_performer()
        {
            var folder = new Series { Id = 50, Title = "Jane Doe", CleanTitle = "janedoe", PerformerId = "jane-id" };
            GivenPerformerScene(folder);

            Subject.Map(_parsedEpisodeInfo, 0, new SingleEpisodeSearchCriteria { Series = folder, Episodes = new List<Episode>() })
                   .Series.Should().Be(folder);
        }
    }
}

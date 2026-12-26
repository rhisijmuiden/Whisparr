using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.Cache;
using NzbDrone.Core.MetadataSource.SkyHook;
using NzbDrone.Core.MetadataSource.SkyHook.Resource;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.MetadataSource.SkyHook
{
    [TestFixture]
    public class SkyHookProxyMappingFixture : CoreTest<SkyHookProxy>
    {
        [SetUp]
        public void Setup()
        {
            Mocker.SetConstant<IMetadataResponseCache>(Mocker.Resolve<MetadataResponseCache>());
        }

        [Test]
        public void should_map_site_and_keep_scene_without_date()
        {
            Mocker.GetMock<ISiteSource>().Setup(s => s.GetSite(94)).Returns(new ShowResource
            {
                ForeignId = 94,
                Title = "Example Site",
                Slug = "example-site",
                FirstAired = "2022-01-02",
                Episodes = new List<EpisodeResource>
                {
                    new EpisodeResource { ForeignId = 1, Year = 2022, ReleaseDate = "2022-01-02", Duration = 30, Title = "One", Credits = new List<ActorResource> { new ActorResource { Name = "Jane", Gender = "Female", ForeignId = 8, Images = new List<ImageResource>() } } },
                    new EpisodeResource { ForeignId = 2, Year = 0, Title = "Two", Credits = new List<ActorResource>() }
                }
            });

            var result = Subject.GetSeriesInfo(94);

            result.Item1.TvdbId.Should().Be(94);
            result.Item1.Year.Should().Be(2022);
            result.Item1.Seasons.Select(s => s.SeasonNumber).Should().Equal(0, 2022);
            result.Item2.Should().HaveCount(2);
            result.Item2[0].TvdbId.Should().Be(1);
            result.Item2[0].Runtime.Should().Be(30);
            result.Item2[0].AirDateUtc.Should().Be(new DateTime(2022, 1, 2));
            result.Item2[0].Actors.Should().ContainSingle(a => a.Name == "Jane" && a.TpdbId == 8);
            result.Item2[1].AirDateUtc.Should().BeNull();
        }

        [Test]
        public void should_show_missing_key_when_searching()
        {
            Mocker.GetMock<ISiteSource>().Setup(s => s.Search(It.IsAny<string>())).Throws(new TpdbApiKeyMissingException());

            Assert.Throws<TpdbApiKeyMissingException>(() => Subject.SearchForNewSeries("Example Site"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_offer_a_studio_that_is_only_there_for_its_movies_as_new_site(bool moviesOnly)
        {
            var show = new ShowResource { ForeignId = 94, Title = "Example Site", Slug = "example-site", Episodes = new List<EpisodeResource>() };
            Mocker.GetMock<ISiteSource>().Setup(s => s.Search(It.IsAny<string>())).Returns(new List<ShowResource> { show });
            Mocker.GetMock<ISiteSource>().Setup(s => s.GetSite(94)).Returns(show);
            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByTvdbId(94)).Returns(new Series { Id = 5, TvdbId = 94, Title = "Example Site", MoviesOnly = moviesOnly });

            Subject.SearchForNewSeries("Example Site").Single().Id.Should().Be(moviesOnly ? 0 : 5);
            Subject.SearchForNewSeries("tpdb:94").Single().Id.Should().Be(moviesOnly ? 0 : 5);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.WatchFolders;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.WatchFolders
{
    [TestFixture]
    public class WatchFolderSiteAdderFixture : CoreTest<WatchFolderSiteAdder>
    {
        private WatchFolder _watchFolder;
        private string _root;

        [SetUp]
        public void Setup()
        {
            _root = @"C:\Import".AsOsAgnostic();
            _watchFolder = new WatchFolder { Id = 1, Path = _root, AutoAddSites = true, AutoAddMonitor = MonitorTypes.Existing };

            Mocker.GetMock<IRootFolderService>().Setup(s => s.All()).Returns(new List<RootFolder> { new RootFolder { Id = 1, Path = @"D:\Sites".AsOsAgnostic() } });
            Mocker.GetMock<IQualityProfileService>().Setup(s => s.All()).Returns(new List<QualityProfile> { new QualityProfile { Id = 3 } });
            Mocker.GetMock<IAddSeriesService>().Setup(s => s.AddSeries(It.IsAny<Series>())).Returns<Series>(s =>
            {
                s.Id = 42;
                return s;
            });
        }

        private string File(string relative)
        {
            return Path.Combine(_root, relative.AsOsAgnostic());
        }

        private void GivenSearchResult(string term, params Series[] results)
        {
            Mocker.GetMock<ISearchForNewSeries>().Setup(s => s.SearchForNewSeries(term)).Returns(new List<Series>(results));
        }

        [Test]
        public void should_take_site_from_release_name_and_folders()
        {
            var candidates = WatchFolderSiteAdder.GetCandidates(_root, File(@"Brazzers Collection 2015\Downloads\Tushy.22.03.14.Jane.Doe.Title.mp4"));

            candidates.Should().Contain("Tushy");
            candidates.Should().Contain("Brazzers");
            candidates.Should().NotContain("Downloads");
        }

        [Test]
        public void should_add_site_whose_name_matches_exactly()
        {
            GivenSearchResult("Blacked", new Series { TvdbId = 7, Title = "Blacked" });

            var result = Subject.TryAddSite(_watchFolder, File(@"Blacked\some scene.mp4"));

            result.Should().NotBeNull();
            result.Series.Id.Should().Be(42);
            result.FoundBy.Should().Be("Blacked");

            Mocker.GetMock<IAddSeriesService>()
                  .Verify(s => s.AddSeries(It.Is<Series>(x => x.TvdbId == 7 && x.QualityProfileId == 3 && x.RootFolderPath == @"D:\Sites".AsOsAgnostic() && x.AddOptions.Monitor == MonitorTypes.Existing && !x.AddOptions.SearchForMissingEpisodes)), Times.Once());
        }

        [Test]
        public void should_not_add_site_with_a_different_name()
        {
            GivenSearchResult("Blacked", new Series { TvdbId = 8, Title = "Blacked Raw" });

            Subject.TryAddSite(_watchFolder, File(@"Blacked\some scene.mp4")).Should().BeNull();
            Mocker.GetMock<IAddSeriesService>().Verify(s => s.AddSeries(It.IsAny<Series>()), Times.Never());
        }

        [Test]
        public void should_use_site_that_is_already_in_library()
        {
            GivenSearchResult("Blacked", new Series { TvdbId = 7, Title = "Blacked" });
            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByTvdbId(7)).Returns(new Series { Id = 5, Title = "Blacked" });

            Subject.TryAddSite(_watchFolder, File(@"Blacked\some scene.mp4")).Series.Id.Should().Be(5);
            Mocker.GetMock<IAddSeriesService>().Verify(s => s.AddSeries(It.IsAny<Series>()), Times.Never());
        }

        [Test]
        public void should_not_search_again_for_a_name_that_was_not_found()
        {
            GivenSearchResult("Unknown Studio");

            Subject.TryAddSite(_watchFolder, File(@"Unknown Studio\a.mp4")).Should().BeNull();
            Subject.TryAddSite(_watchFolder, File(@"Unknown Studio\b.mp4")).Should().BeNull();

            Mocker.GetMock<ISearchForNewSeries>().Verify(s => s.SearchForNewSeries("Unknown Studio"), Times.Once());
        }

        [Test]
        public void should_not_throw_when_lookup_fails()
        {
            Mocker.GetMock<ISearchForNewSeries>().Setup(s => s.SearchForNewSeries(It.IsAny<string>())).Throws(new InvalidOperationException("down"));

            // The second file gets the same answer without another lookup
            Subject.TryAddSite(_watchFolder, File(@"Blacked\a.mp4")).Problem.Should().Be("WatchFolderReasonSiteLookupFailed");
            Subject.TryAddSite(_watchFolder, File(@"Blacked\b.mp4")).Problem.Should().Be("WatchFolderReasonSiteLookupFailed");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_try_studio_from_video_hash_first()
        {
            GivenSearchResult("Tushy", new Series { TvdbId = 9, Title = "Tushy" });

            var result = Subject.TryAddSite(_watchFolder, File(@"video_0001.mp4"), new[] { "Tushy" });

            result.FoundBy.Should().Be("Tushy");
            result.IsNew.Should().BeTrue();
        }

        [Test]
        public void should_not_add_anything_in_dry_run()
        {
            GivenSearchResult("Blacked", new Series { TvdbId = 7, Title = "Blacked" });

            var result = Subject.TryAddSite(_watchFolder, File(@"Blacked\some scene.mp4"), null, true);

            result.Series.Title.Should().Be("Blacked");
            result.Series.Id.Should().Be(0);
            Mocker.GetMock<IAddSeriesService>().Verify(s => s.AddSeries(It.IsAny<Series>()), Times.Never());
        }

        [Test]
        public void should_say_why_site_could_not_be_added()
        {
            GivenSearchResult("Blacked", new Series { TvdbId = 7, Title = "Blacked" });
            Mocker.GetMock<IAddSeriesService>().Setup(s => s.AddSeries(It.IsAny<Series>())).Throws(new FluentValidation.ValidationException("folder in use"));

            var result = Subject.TryAddSite(_watchFolder, File(@"Blacked\a.mp4"));

            result.Series.Should().BeNull();
            result.Problem.Should().Be("WatchFolderReasonSiteAddFailed");
            result.ProblemDetail.Should().Contain("folder in use");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_add_a_site_that_is_only_there_for_its_movies()
        {
            GivenSearchResult("Blacked", new Series { TvdbId = 7, Title = "Blacked" });
            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByTvdbId(7)).Returns(new Series { Id = 5, Title = "Blacked", MoviesOnly = true });

            Subject.TryAddSite(_watchFolder, File(@"Blacked\some scene.mp4")).IsNew.Should().BeTrue();
            Mocker.GetMock<IAddSeriesService>().Verify(s => s.AddSeries(It.Is<Series>(x => x.TvdbId == 7)), Times.Once());
        }

        [Test]
        public void should_add_the_scenes_of_a_movie_studio_by_id()
        {
            var studio = new Series { Id = 5, TvdbId = 7, Title = "Studio", MoviesOnly = true };
            GivenSearchResult("tpdb:7", new Series { TvdbId = 7, Title = "Studio" });

            Subject.TryAddScenes(_watchFolder, studio, true).Series.Should().Be(studio);
            Mocker.GetMock<IAddSeriesService>().Verify(s => s.AddSeries(It.IsAny<Series>()), Times.Never());

            Subject.TryAddScenes(_watchFolder, studio).IsNew.Should().BeTrue();
            Mocker.GetMock<IAddSeriesService>().Verify(s => s.AddSeries(It.Is<Series>(x => x.TvdbId == 7 && x.QualityProfileId == 3)), Times.Once());
        }

        [Test]
        public void should_not_keep_asking_for_a_movie_studio_that_is_unknown_as_site()
        {
            var studio = new Series { Id = 5, TvdbId = 7, Title = "Studio", MoviesOnly = true };
            GivenSearchResult("tpdb:7");

            Subject.TryAddScenes(_watchFolder, studio).Should().BeNull();
            Subject.TryAddScenes(_watchFolder, studio).Should().BeNull();

            Mocker.GetMock<ISearchForNewSeries>().Verify(s => s.SearchForNewSeries("tpdb:7"), Times.Once());
        }
    }
}

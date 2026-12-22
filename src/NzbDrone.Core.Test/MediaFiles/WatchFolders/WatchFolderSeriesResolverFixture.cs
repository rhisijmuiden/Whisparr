using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.MediaFiles.WatchFolders;
using NzbDrone.Core.MetadataSource.StashDb;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.WatchFolders
{
    [TestFixture]
    public class WatchFolderSeriesResolverFixture : CoreTest<WatchFolderSeriesResolver>
    {
        private string _root;
        private Series _brazzers;

        [SetUp]
        public void Setup()
        {
            _root = @"C:\Dump".AsOsAgnostic();
            _brazzers = new Series { Id = 7, Title = "Brazzers", CleanTitle = "brazzers" };
        }

        [TestCase("Brazzers Collection 2015-2018", "Brazzers")]
        [TestCase("[SiteRip] Brazzers (2019) 1080p", "Brazzers")]
        [TestCase("Brazzers.Complete.Pack.Part 2", "Brazzers")]
        [TestCase("Brazzers_2015", "Brazzers")]
        [TestCase("The Real Workout - Full Siterip", "The Real Workout")]
        public void should_strip_collection_words_from_folder_names(string folder, string expected)
        {
            WatchFolderSeriesResolver.CleanCollectionName(folder).Should().Be(expected);
        }

        [Test]
        public void should_match_site_from_parent_folder()
        {
            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.FindByTitle("Brazzers"))
                  .Returns(_brazzers);

            var file = Path.Combine(_root, "Brazzers Collection 2015-2018", "Some scene title.mp4");

            var result = Subject.Resolve(_root, file);

            result.Series.Should().Be(_brazzers);
            result.MatchedBy.Should().Be("Folder:Brazzers Collection 2015-2018");
        }

        [Test]
        public void should_match_site_from_grandparent_folder()
        {
            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.FindByTitle("Brazzers"))
                  .Returns(_brazzers);

            var file = Path.Combine(_root, "Brazzers", "2016", "Some scene title.mp4");

            Subject.Resolve(_root, file).Series.Should().Be(_brazzers);
        }

        [Test]
        public void should_not_look_at_the_watch_folder_itself_or_above()
        {
            var root = Path.Combine(@"C:\Brazzers".AsOsAgnostic(), "Dump");

            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.FindByTitle(It.IsAny<string>()))
                  .Returns<string>(t => t.Contains("Brazzers") || t == "Dump" ? _brazzers : null);

            var result = Subject.Resolve(root, Path.Combine(root, "random file.mp4"));

            result.Series.Should().BeNull();
            result.Tried.Should().Contain("FileName").And.Contain("SceneTitle");
        }

        [Test]
        public void should_accept_inexact_site_only_at_start_of_folder_name()
        {
            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.FindByTitleInexact(It.IsAny<string>()))
                  .Returns(_brazzers);

            Subject.Resolve(_root, Path.Combine(_root, "BrazzersExxtra Dump", "x.mp4")).Series.Should().Be(_brazzers);
            Subject.Resolve(_root, Path.Combine(_root, "My old Brazzers stuff", "x.mp4")).Series.Should().BeNull();
        }

        [Test]
        public void should_prefer_scene_title_over_folder()
        {
            var other = new Series { Id = 9, Title = "Other" };

            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.FindByTitle("Brazzers"))
                  .Returns(_brazzers);

            Mocker.GetMock<IFindScenesByTitle>()
                  .Setup(s => s.FindScene(It.IsAny<string[]>()))
                  .Returns(new Episode { SeriesId = 9, Title = "A Long Scene Title" });

            Mocker.GetMock<ISeriesService>()
                  .Setup(s => s.GetSeries(9))
                  .Returns(other);

            var result = Subject.Resolve(_root, Path.Combine(_root, "Brazzers", "A Long Scene Title.mp4"));

            result.Series.Should().Be(other);
            result.MatchedBy.Should().Be("SceneTitle");
        }

        [Test]
        public void should_use_learned_folder_rule_first()
        {
            var watchFolder = new WatchFolder { Id = 3, Path = _root };
            Mocker.GetMock<IWatchFolderRuleRepository>()
                  .Setup(s => s.GetByWatchFolder(3))
                  .Returns(new List<WatchFolderRule> { new WatchFolderRule { FolderPath = Path.Combine(_root, "Mixed"), SeriesId = 7 } });
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(7)).Returns(_brazzers);

            var result = Subject.Resolve(watchFolder, Path.Combine(_root, "Mixed", "Sub", "random.mp4"));

            result.Series.Should().Be(_brazzers);
            result.MatchedBy.Should().Be("Learned");
        }

        [Test]
        public void should_find_site_by_video_hash()
        {
            Mocker.GetMock<IStashDbProxy>().SetupGet(s => s.CanLookUpHashes).Returns(true);
            Mocker.GetMock<IVideoHashService>().Setup(s => s.TryComputeHash(It.IsAny<string>())).Returns("abc");
            Mocker.GetMock<IStashDbProxy>()
                  .Setup(s => s.FindByOsHashAnywhere("abc"))
                  .Returns(new List<StashDbScene> { new StashDbScene { Studio = "Brazzers Exxtra", ParentStudio = "Brazzers" } });
            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByTitle("Brazzers")).Returns(_brazzers);

            var result = Subject.Resolve(_root, Path.Combine(_root, "video_0001.mp4"));

            result.Series.Should().Be(_brazzers);
            result.MatchedBy.Should().Be("Hash");
        }

        [Test]
        public void should_suggest_hash_studio_that_is_not_in_library()
        {
            Mocker.GetMock<IStashDbProxy>().SetupGet(s => s.CanLookUpHashes).Returns(true);
            Mocker.GetMock<IVideoHashService>().Setup(s => s.TryComputeHash(It.IsAny<string>())).Returns("abc");
            Mocker.GetMock<IStashDbProxy>()
                  .Setup(s => s.FindByOsHashAnywhere("abc"))
                  .Returns(new List<StashDbScene> { new StashDbScene { Studio = "Tushy" } });

            var result = Subject.Resolve(_root, Path.Combine(_root, "video_0001.mp4"));

            result.Series.Should().BeNull();
            result.SuggestedSites.Should().Contain("Tushy");
        }

        [Test]
        public void should_find_site_by_web_address_in_front_of_title()
        {
            Mocker.GetMock<ISeriesService>().Setup(s => s.FindByTitle("Kimholland")).Returns(_brazzers);

            var result = Subject.Resolve(_root, Path.Combine(_root, "Some title", "Kimholland.nl - Some title.flv"));

            result.Series.Should().Be(_brazzers);
            result.MatchedBy.Should().Be("FileName");
        }

        [Test]
        public void should_keep_error_of_failed_hash_lookup()
        {
            Mocker.GetMock<IStashDbProxy>().SetupGet(s => s.CanLookUpHashes).Returns(true);
            Mocker.GetMock<IVideoHashService>().Setup(s => s.TryComputeHash(It.IsAny<string>())).Returns("abc");
            Mocker.GetMock<IStashDbProxy>().Setup(s => s.FindByOsHashAnywhere("abc")).Throws(new StashDbException("status 429"));

            Subject.Resolve(_root, Path.Combine(_root, "video_0001.mp4")).HashLookupError.Should().Be("status 429");
            ExceptionVerification.ExpectedWarns(1);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.VideoHash
{
    [TestFixture]
    public class DuplicateCleanupServiceFixture : CoreTest<DuplicateCleanupService>
    {
        private Series _series;
        private List<EpisodeFile> _hashDuplicates;
        private List<EpisodeFile> _orphans;
        private List<Episode> _episodes;

        [SetUp]
        public void Setup()
        {
            _series = new Series { Id = 1, Path = @"C:\Media\Site".AsOsAgnostic() };
            _hashDuplicates = new List<EpisodeFile>();
            _orphans = new List<EpisodeFile>();
            _episodes = new List<Episode>();

            Mocker.GetMock<IMediaFileRepository>().Setup(s => s.GetFilesWithDuplicateOsHash()).Returns(() => _hashDuplicates);
            Mocker.GetMock<IMediaFileRepository>().Setup(s => s.GetFilesWithoutEpisodes()).Returns(() => _orphans);
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodesBySeries(It.IsAny<List<int>>())).Returns(() => _episodes);
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodesByFileId(It.IsAny<int>()))
                  .Returns<int>(id => _episodes.Where(e => e.EpisodeFileId == id).ToList());
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(It.IsAny<IEnumerable<int>>())).Returns(new List<Series> { _series });
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetParentFolder(It.IsAny<string>())).Returns<string>(p => System.IO.Path.GetDirectoryName(p));
        }

        private EpisodeFile File(int id, long size, string name, string hash = null, int daysOld = 0)
        {
            return new EpisodeFile
            {
                Id = id,
                SeriesId = 1,
                Size = size,
                RelativePath = name,
                OsHash = hash,
                DateAdded = DateTime.UtcNow.AddDays(-daysOld)
            };
        }

        [TestCase("Teeny Taboo - 2024-09-12 - Title [WEBDL-1080p].mp4", "2024-09-12")]
        [TestCase("teenytaboo.24.09.12.rose.carter.mp4", "2024-09-12")]
        [TestCase("site_2023_06_02_name.mkv", "2023-06-02")]
        [TestCase("no date here.mp4", null)]
        [TestCase("site.24.13.40.name.mp4", null)]
        public void should_parse_air_date(string name, string expected)
        {
            DuplicateCleanupService.ParseAirDate(name).Should().Be(expected);
        }

        [Test]
        public void should_keep_file_linked_to_scene_when_identical()
        {
            var orphan = File(304, 100, "Site - 2024-09-12 - Title.mp4", "abc", 1);
            var linked = File(319, 100, "site.24.09.12.name.mp4", "abc");
            _hashDuplicates.AddRange(new[] { orphan, linked });
            _orphans.Add(orphan);
            _episodes.Add(new Episode { Id = 10, SeriesId = 1, AirDate = "2024-09-12", EpisodeFileId = 319 });

            var plan = Subject.GetPlan();

            plan.Should().HaveCount(1);
            plan[0].Keep.Id.Should().Be(319);
            plan[0].Remove.Select(f => f.Id).Should().BeEquivalentTo(new[] { 304 });
            plan[0].Match.Should().Be(DuplicateCleanupMatch.Identical);
        }

        [Test]
        public void should_group_orphan_with_same_scene_and_keep_largest()
        {
            var linked = File(1, 500, "Site - 2024-01-01 - Scene [WEBDL-720p].mp4", "aaa");
            var orphan = File(2, 900, "Site - 2024-01-01 - Scene [WEBDL-2160p].mp4", "bbb");
            _orphans.Add(orphan);
            _episodes.Add(new Episode { Id = 10, SeriesId = 1, AirDate = "2024-01-01", EpisodeFileId = 1 });
            Mocker.GetMock<IMediaFileService>().Setup(s => s.Get(It.IsAny<IEnumerable<int>>())).Returns(new List<EpisodeFile> { linked });

            var plan = Subject.GetPlan();

            plan.Should().HaveCount(1);
            plan[0].Keep.Id.Should().Be(2);
            plan[0].Remove.Single().Id.Should().Be(1);
            plan[0].Match.Should().Be(DuplicateCleanupMatch.SameScene);
            plan[0].Savings.Should().Be(500);
        }

        [Test]
        public void should_not_group_when_two_scenes_share_the_date()
        {
            var orphan = File(2, 900, "Site - 2024-01-01 - Other.mp4", "bbb");
            _orphans.Add(orphan);
            _episodes.Add(new Episode { Id = 10, SeriesId = 1, AirDate = "2024-01-01", EpisodeFileId = 1 });
            _episodes.Add(new Episode { Id = 11, SeriesId = 1, AirDate = "2024-01-01", EpisodeFileId = 3 });

            Subject.GetPlan().Should().BeEmpty();
        }

        [Test]
        public void should_relink_scene_to_kept_file_when_removing_smaller_linked_file()
        {
            var linked = File(1, 500, "Site - 2024-01-01 - Scene [WEBDL-720p].mp4", "aaa");
            var orphan = File(2, 900, "Site - 2024-01-01 - Scene [WEBDL-2160p].mp4", "bbb");
            _orphans.Add(orphan);
            var episode = new Episode { Id = 10, SeriesId = 1, AirDate = "2024-01-01", EpisodeFileId = 1 };
            _episodes.Add(episode);
            Mocker.GetMock<IMediaFileService>().Setup(s => s.Get(It.IsAny<IEnumerable<int>>())).Returns(new List<EpisodeFile> { linked });

            var result = Subject.RemoveSmallerDuplicates();

            result.Removed.Should().Be(1);
            result.FreedBytes.Should().Be(500);
            Mocker.GetMock<IRecycleBinProvider>().Verify(s => s.DeleteFile(It.Is<string>(p => p.EndsWith("[WEBDL-720p].mp4")), It.IsAny<string>()), Times.Once());
            Mocker.GetMock<IMediaFileService>().Verify(s => s.Delete(linked, DeleteMediaFileReason.Upgrade), Times.Once());
            Mocker.GetMock<IEpisodeService>().Verify(s => s.UpdateEpisodes(It.Is<List<Episode>>(l => l.Single().EpisodeFileId == 2)), Times.Once());
        }

        [Test]
        public void should_not_remove_anything_when_kept_file_is_missing()
        {
            var a = File(1, 100, "a.mp4", "abc");
            var b = File(2, 100, "b.mp4", "abc", 3);
            _hashDuplicates.AddRange(new[] { a, b });
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(false);

            var result = Subject.RemoveSmallerDuplicates();

            result.Removed.Should().Be(0);
            result.Skipped.Should().Be(1);
            Mocker.GetMock<IMediaFileService>().Verify(s => s.Delete(It.IsAny<EpisodeFile>(), It.IsAny<DeleteMediaFileReason>()), Times.Never());
            ExceptionVerification.ExpectedWarns(1);
        }
    }
}

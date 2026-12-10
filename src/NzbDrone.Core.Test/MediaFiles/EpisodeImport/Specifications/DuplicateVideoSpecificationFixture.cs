using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.EpisodeImport.Specifications;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.EpisodeImport.Specifications
{
    [TestFixture]
    public class DuplicateVideoSpecificationFixture : CoreTest<DuplicateVideoSpecification>
    {
        private LocalEpisode _localEpisode;

        [SetUp]
        public void Setup()
        {
            _localEpisode = new LocalEpisode
            {
                Path = @"C:\Downloads\scene.mp4".AsOsAgnostic(),
                Size = 1000
            };

            Mocker.GetMock<IConfigService>().SetupGet(s => s.RejectDuplicateVideos).Returns(true);
            Mocker.GetMock<IVideoHashService>().Setup(s => s.GetHash(_localEpisode)).Returns("abc");
        }

        private void GivenLibraryFile(long size)
        {
            Mocker.GetMock<IVideoHashService>()
                  .Setup(s => s.FindDuplicates("abc", It.IsAny<string>()))
                  .Returns(new List<EpisodeFile> { new EpisodeFile { RelativePath = "2024/old.mp4", Size = size } });
        }

        [Test]
        public void should_accept_when_no_duplicate()
        {
            Mocker.GetMock<IVideoHashService>().Setup(s => s.FindDuplicates("abc", It.IsAny<string>())).Returns(new List<EpisodeFile>());

            Subject.IsSatisfiedBy(_localEpisode, null).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_reject_same_hash_and_size()
        {
            GivenLibraryFile(1000);

            Subject.IsSatisfiedBy(_localEpisode, null).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_accept_same_hash_but_other_size()
        {
            GivenLibraryFile(2000);

            Subject.IsSatisfiedBy(_localEpisode, null).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_accept_when_disabled()
        {
            GivenLibraryFile(1000);
            Mocker.GetMock<IConfigService>().SetupGet(s => s.RejectDuplicateVideos).Returns(false);

            Subject.IsSatisfiedBy(_localEpisode, null).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_accept_existing_library_files()
        {
            GivenLibraryFile(1000);
            _localEpisode.ExistingFile = true;

            Subject.IsSatisfiedBy(_localEpisode, null).Accepted.Should().BeTrue();
        }
    }
}

using System;
using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Update;

namespace NzbDrone.Core.Test.UpdateTests
{
    [TestFixture]
    public class UpdateStatusServiceFixture : CoreTest<UpdateStatusService>
    {
        private Dictionary<string, object> _saved;

        [SetUp]
        public void Setup()
        {
            _saved = null;

            Mocker.GetMock<IConfigFileProvider>().SetupGet(c => c.Branch).Returns("v2");
            Mocker.GetMock<IConfigFileProvider>().SetupGet(c => c.GithubOwnerRepo).Returns(UpdateChannels.DefaultGithubOwnerRepo);
            Mocker.GetMock<IConfigFileProvider>()
                  .Setup(c => c.SaveConfigDictionary(It.IsAny<Dictionary<string, object>>()))
                  .Callback<Dictionary<string, object>>(d => _saved = d);
        }

        [TestCase(UpdateChannel.Production, "v2")]
        [TestCase(UpdateChannel.Test, "v2-develop")]
        public void should_store_channel_as_branch(UpdateChannel channel, string branch)
        {
            Subject.SaveSettings(channel, true, "rhisijmuiden/Whisparr");

            _saved["Branch"].Should().Be(branch);
            _saved["UpdateAutomatically"].Should().Be(true);
            _saved["GithubOwnerRepo"].Should().Be("rhisijmuiden/Whisparr");
        }

        [Test]
        public void should_fall_back_to_default_repository_when_empty()
        {
            Subject.SaveSettings(UpdateChannel.Production, false, "  ");

            _saved["GithubOwnerRepo"].Should().Be(UpdateChannels.DefaultGithubOwnerRepo);
        }

        [TestCase("not a repo")]
        [TestCase("https://github.com/rhisijmuiden/Whisparr")]
        [TestCase("owner/")]
        public void should_reject_invalid_repository(string repo)
        {
            Assert.Throws<ArgumentException>(() => Subject.SaveSettings(UpdateChannel.Production, false, repo));
            _saved.Should().BeNull();
        }

        [Test]
        public void should_report_available_update_from_last_check()
        {
            Mocker.GetMock<ICheckUpdateService>().SetupGet(c => c.LastResult).Returns(new UpdateCheckResult
            {
                CheckedAt = DateTime.UtcNow,
                Branch = "v2",
                Package = new UpdatePackage
                {
                    Version = Semver.SemVersion.ParsedFrom(2, 3, 0, "release.9"),
                    FileName = "Whisparr.2.3.0.9.win-x64.zip"
                }
            });

            var status = Subject.GetStatus();

            status.UpdateAvailable.Should().BeTrue();
            status.LatestVersion.Should().Be("2.3.0.9");
            status.Channel.Should().Be(UpdateChannel.Production);
        }

        [Test]
        public void should_ignore_last_check_of_another_channel()
        {
            Mocker.GetMock<ICheckUpdateService>().SetupGet(c => c.LastResult).Returns(new UpdateCheckResult
            {
                CheckedAt = DateTime.UtcNow,
                Branch = "v2-develop",
                Package = new UpdatePackage { Version = Semver.SemVersion.ParsedFrom(2, 3, 0, "release.9") }
            });

            Subject.GetStatus().UpdateAvailable.Should().BeFalse();
        }
    }
}

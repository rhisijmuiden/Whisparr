using System;
using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MetadataSource.Cache;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MetadataSource.Cache
{
    [TestFixture]
    public class MetadataResponseCacheFixture : CoreTest<MetadataResponseCache>
    {
        private void GivenLifetime(int minutes)
        {
            Mocker.GetMock<IConfigService>().SetupGet(s => s.MetadataCacheMinutes).Returns(minutes);
        }

        [Test]
        public void should_only_call_factory_once_while_cached()
        {
            GivenLifetime(60);
            var calls = 0;

            Subject.Get("site", "1", () => new List<int> { ++calls });
            var second = Subject.Get("site", "1", () => new List<int> { ++calls });

            calls.Should().Be(1);
            second.Should().Equal(1);
            Subject.GetStatistics().Hits.Should().Be(1);
        }

        [Test]
        public void should_not_cache_when_disabled()
        {
            GivenLifetime(0);
            var calls = 0;

            Subject.Get("site", "1", () => new List<int> { ++calls });
            Subject.Get("site", "1", () => new List<int> { ++calls });

            calls.Should().Be(2);
        }

        [Test]
        public void should_not_cache_failures()
        {
            GivenLifetime(60);

            Assert.Throws<InvalidOperationException>(() => Subject.Get<List<int>>("site", "1", () => throw new InvalidOperationException()));

            Subject.Get("site", "1", () => new List<int> { 5 }).Should().Equal(5);
        }

        [Test]
        public void should_refetch_after_invalidate()
        {
            GivenLifetime(60);
            var calls = 0;

            Subject.Get("site", "1", () => new List<int> { ++calls });
            Subject.Invalidate("site", "1");
            Subject.Get("site", "1", () => new List<int> { ++calls });

            calls.Should().Be(2);
        }

        [Test]
        public void should_keep_areas_apart()
        {
            GivenLifetime(60);

            Subject.Get("site", "1", () => "a");
            Subject.Get("search", "1", () => "b").Should().Be("b");
        }
    }
}

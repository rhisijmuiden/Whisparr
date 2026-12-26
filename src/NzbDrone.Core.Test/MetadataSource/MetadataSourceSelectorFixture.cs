using System;
using System.Net;
using System.Net.Http;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MetadataSource
{
    [TestFixture]
    public class MetadataSourceSelectorFixture : CoreTest<MetadataSourceSelector>
    {
        private int _whisparrCalls;

        [SetUp]
        public void Setup()
        {
            _whisparrCalls = 0;
            Mocker.GetMock<IConfigService>().SetupGet(c => c.TpdbApiKey).Returns("key");
        }

        private void GivenSetting(SiteMetadataProvider provider)
        {
            Mocker.GetMock<IConfigService>().SetupGet(c => c.SiteMetadataProvider).Returns(provider);
        }

        private string Select(Exception whisparrError = null, Exception tpdbError = null)
        {
            return Subject.Select(
                () =>
                {
                    _whisparrCalls++;
                    return whisparrError == null ? "whisparr" : throw whisparrError;
                },
                () => tpdbError == null ? "tpdb" : throw tpdbError);
        }

        private static HttpException HttpError(HttpStatusCode status)
        {
            var request = new HttpRequest("https://example.com");
            return new HttpException(request, new HttpResponse(request, new HttpHeader(), "", status));
        }

        [Test]
        public void should_use_whisparr_first()
        {
            Select().Should().Be("whisparr");
        }

        [Test]
        public void should_use_theporndb_only()
        {
            GivenSetting(SiteMetadataProvider.ThePornDb);

            Select().Should().Be("tpdb");
            _whisparrCalls.Should().Be(0);
        }

        [Test]
        public void should_not_fall_back_when_set_to_whisparr()
        {
            GivenSetting(SiteMetadataProvider.Whisparr);

            Assert.Throws<HttpException>(() => Select(HttpError(HttpStatusCode.BadGateway)));
        }

        [TestCase(HttpStatusCode.InternalServerError)]
        [TestCase(HttpStatusCode.ServiceUnavailable)]
        [TestCase((HttpStatusCode)522)]
        public void should_fall_back_on_server_error_and_ask_whisparr_again_next_time(HttpStatusCode status)
        {
            Select(HttpError(status)).Should().Be("tpdb");
            Select(HttpError(status)).Should().Be("tpdb");

            _whisparrCalls.Should().Be(2);
            ExceptionVerification.ExpectedWarns(2);
        }

        [Test]
        public void should_skip_whisparr_for_a_while_when_it_cannot_be_reached()
        {
            Select(new HttpRequestException("refused")).Should().Be("tpdb");
            Select().Should().Be("tpdb");

            _whisparrCalls.Should().Be(1);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_fall_back_on_timeout()
        {
            Select(new WebException("timed out")).Should().Be("tpdb");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_not_fall_back_on_not_found()
        {
            Assert.Throws<SeriesNotFoundException>(() => Select(new SeriesNotFoundException(1)));
        }

        [TestCase(HttpStatusCode.BadRequest)]
        [TestCase(HttpStatusCode.TooManyRequests)]
        public void should_not_fall_back_on_client_error(HttpStatusCode status)
        {
            Assert.Throws<HttpException>(() => Select(HttpError(status)));
        }

        [Test]
        public void should_not_fall_back_without_key()
        {
            Mocker.GetMock<IConfigService>().SetupGet(c => c.TpdbApiKey).Returns("");

            Assert.Throws<HttpException>(() => Select(HttpError(HttpStatusCode.BadGateway)));
        }

        [Test]
        public void should_not_report_not_found_from_the_fallback()
        {
            Assert.Throws<HttpException>(() => Select(HttpError(HttpStatusCode.BadGateway), new SeriesNotFoundException(1)));
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_fall_back_when_whisparr_sends_a_web_page()
        {
            var request = new HttpRequest("https://example.com");
            var error = new UnexpectedHtmlContentException(new HttpResponse(request, new HttpHeader(), "<html>"));

            Select(error).Should().Be("tpdb");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_know_which_source_is_in_use()
        {
            Subject.IsUsingThePornDb.Should().BeFalse();

            Select(HttpError(HttpStatusCode.BadGateway));
            Subject.IsUsingThePornDb.Should().BeTrue();

            Select();
            Subject.IsUsingThePornDb.Should().BeFalse();

            GivenSetting(SiteMetadataProvider.ThePornDb);
            Subject.IsUsingThePornDb.Should().BeTrue();
            ExceptionVerification.ExpectedWarns(1);
        }
    }
}

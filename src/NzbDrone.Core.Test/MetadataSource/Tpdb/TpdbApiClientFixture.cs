using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using FluentAssertions;
using Moq;
using NLog;
using NLog.Config;
using NLog.Targets;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MetadataSource.Tpdb;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MetadataSource.Tpdb
{
    [TestFixture]
    public class TpdbApiClientFixture : CoreTest<TpdbApiClient>
    {
        private const string ApiKey = "very-secret-key-123";
        private const string EmptyPage = @"{""data"":[],""meta"":{""current_page"":1,""last_page"":1,""per_page"":10,""total"":0}}";

        private List<TimeSpan> _waits;
        private List<string> _sentAuthorization;
        private List<string> _urls;

        [SetUp]
        public void Setup()
        {
            _waits = new List<TimeSpan>();
            _sentAuthorization = new List<string>();
            _urls = new List<string>();
            Mocker.GetMock<IConfigService>().SetupGet(c => c.TpdbApiKey).Returns(ApiKey);
            Subject.Wait = _waits.Add;
        }

        private void GivenAnswers(params (HttpStatusCode Status, string Content, string RetryAfter)[] answers)
        {
            var queue = new Queue<(HttpStatusCode Status, string Content, string RetryAfter)>(answers);

            Mocker.GetMock<IHttpClient>()
                  .Setup(c => c.Get(It.IsAny<HttpRequest>()))
                  .Returns<HttpRequest>(r =>
                  {
                      _sentAuthorization.Add(r.Headers.GetSingleValue("Authorization"));
                      _urls.Add(r.Url.FullUri);

                      // The last answer keeps coming
                      var answer = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
                      var headers = new HttpHeader();

                      if (answer.RetryAfter != null)
                      {
                          headers.Add("Retry-After", answer.RetryAfter);
                      }

                      return new HttpResponse(r, headers, answer.Content, answer.Status);
                  });
        }

        [Test]
        public void should_read_a_page()
        {
            GivenAnswers((HttpStatusCode.OK, @"{""data"":[{""_id"":1,""date"":""2024-05-06""}],""meta"":{""current_page"":2,""last_page"":3,""per_page"":1,""total"":3}}", null));

            var page = Subject.GetPage("scenes", new Dictionary<string, string> { ["q"] = "a b" }, 2, 1);

            page.Data.Should().ContainSingle();
            page.Data[0]["date"].ToString().Should().Be("2024-05-06");
            page.CurrentPage.Should().Be(2);
            page.LastPage.Should().Be(3);
            page.PerPage.Should().Be(1);
            page.Total.Should().Be(3);
            page.HasTotal.Should().BeTrue();
            _sentAuthorization.Should().Equal("Bearer " + ApiKey);
            _urls.Single().Should().StartWith("https://api.theporndb.net/scenes?").And.Contain("page=2").And.Contain("per_page=1");
        }

        [Test]
        public void should_say_when_there_is_no_total()
        {
            GivenAnswers((HttpStatusCode.OK, @"{""data"":[{""_id"":1}]}", null));

            Subject.GetPage("scenes", null, 1, 100).HasTotal.Should().BeFalse();
        }

        [Test]
        public void should_get_item()
        {
            GivenAnswers((HttpStatusCode.OK, @"{""data"":{""_id"":12}}", null));

            Subject.GetItem("movies", "12")["_id"].ToString().Should().Be("12");
            _urls.Should().Equal("https://api.theporndb.net/movies/12");
        }

        [Test]
        public void should_throw_not_found()
        {
            GivenAnswers((HttpStatusCode.NotFound, "{}", null));

            Assert.Throws<TpdbNotFoundException>(() => Subject.GetItem("movies", "12")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        [TestCase("")]
        [TestCase("  ")]
        [TestCase(null)]
        public void should_throw_without_key(string key)
        {
            Mocker.GetMock<IConfigService>().SetupGet(c => c.TpdbApiKey).Returns(key);

            Assert.Throws<TpdbApiKeyMissingException>(() => Subject.GetItem("movies", "12"));
            Mocker.GetMock<IHttpClient>().Verify(c => c.Get(It.IsAny<HttpRequest>()), Times.Never());
        }

        [TestCase(HttpStatusCode.Unauthorized)]
        [TestCase(HttpStatusCode.Forbidden)]
        public void should_throw_on_rejected_key(HttpStatusCode status)
        {
            GivenAnswers((status, "{}", null));

            Assert.Throws<TpdbApiKeyRejectedException>(() => Subject.GetItem("movies", "12")).Message.Should().Contain("rejected the API key");
        }

        [Test]
        public void should_not_send_a_key_that_cannot_be_a_header()
        {
            Mocker.GetMock<IConfigService>().SetupGet(c => c.TpdbApiKey).Returns("secret\nkey");

            var ex = Assert.Throws<TpdbApiKeyRejectedException>(() => Subject.GetItem("movies", "12"));

            ex.ToString().Should().NotContain("secret");
        }

        [Test]
        public void should_wait_as_long_as_asked_and_retry()
        {
            GivenAnswers((HttpStatusCode.TooManyRequests, "", "7"), (HttpStatusCode.TooManyRequests, "", null), (HttpStatusCode.OK, EmptyPage, null));

            Subject.GetPage("scenes", null, 1, 10).Total.Should().Be(0);

            _waits.Should().Equal(TimeSpan.FromSeconds(7), TpdbApiClient.DefaultRetryAfter);
        }

        [Test]
        public void should_give_up_after_a_number_of_tries()
        {
            GivenAnswers((HttpStatusCode.TooManyRequests, "", "1"));

            Assert.Throws<TooManyRequestsException>(() => Subject.GetPage("scenes", null, 1, 10));

            _urls.Should().HaveCount(TpdbApiClient.MaxAttempts);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_not_wait_longer_than_the_maximum()
        {
            GivenAnswers((HttpStatusCode.TooManyRequests, "", "3600"));

            Assert.Throws<TooManyRequestsException>(() => Subject.GetPage("scenes", null, 1, 10));

            _waits.Should().BeEmpty();
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_show_why_the_server_refused_a_request()
        {
            GivenAnswers((HttpStatusCode.UnprocessableEntity, @"{""message"":""The per page field is too high {0}.""}", null));

            Assert.Throws<HttpException>(() => Subject.GetPage("scenes", null, 1, 10)).Message.Should().Contain("422").And.Contain("The per page field is too high {0}.");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_shorten_a_long_server_message()
        {
            GivenAnswers((HttpStatusCode.InternalServerError, new string('x', 5000), null));

            var message = Assert.Throws<HttpException>(() => Subject.GetPage("scenes", null, 1, 10)).Message;

            message.Should().Contain(new string('x', 300)).And.NotContain(new string('x', 301));
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_throw_on_answer_that_is_not_json()
        {
            GivenAnswers((HttpStatusCode.OK, "<html>", null));

            Assert.Throws<TpdbInvalidAnswerException>(() => Subject.GetPage("scenes", null, 1, 10)).Message.Should().Contain("not valid JSON");
        }

        [Test]
        public void should_throw_when_data_is_missing()
        {
            GivenAnswers((HttpStatusCode.OK, @"{""message"":""x""}", null));

            Assert.Throws<TpdbInvalidAnswerException>(() => Subject.GetPage("scenes", null, 1, 10));
        }

        [TestCase(HttpStatusCode.InternalServerError)]
        [TestCase(HttpStatusCode.TooManyRequests)]
        [TestCase(HttpStatusCode.Unauthorized)]
        [TestCase(HttpStatusCode.NotFound)]
        public void should_never_show_the_key(HttpStatusCode status)
        {
            GivenAnswers((status, "{}", null));

            var target = new MemoryTarget { Layout = "${message} ${exception:format=tostring}" };
            var factory = new LogFactory();
            var config = new LoggingConfiguration(factory);
            config.AddRule(LogLevel.Trace, LogLevel.Fatal, target);
            factory.Configuration = config;

            var client = new TpdbApiClient(Mocker.GetMock<IHttpClient>().Object, Mocker.GetMock<IConfigService>().Object, factory.GetLogger("test")) { Wait = _ => { } };
            var ex = Assert.Catch(() => client.GetPage("scenes", null, 1, 10));

            _sentAuthorization.First().Should().Contain(ApiKey);
            ex.ToString().Should().NotContain(ApiKey);
            target.Logs.Should().NotContain(l => l.Contains(ApiKey));

            if (ex is HttpException httpException)
            {
                target.Logs.Should().NotBeEmpty();
                httpException.Request.Headers.ContainsKey("Authorization").Should().BeFalse();
            }
        }
    }
}

using System;
using System.Net;
using System.Net.Http;
using System.Runtime.ExceptionServices;
using System.Threading;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MetadataSource.Tpdb;

namespace NzbDrone.Core.MetadataSource
{
    public interface IMetadataSourceSelector
    {
        // Runs the call against the source chosen under Settings > Metadata Source
        T Select<T>(Func<T> whisparr, Func<T> thePornDb);

        // ThePornDB sends a site in many small pages, so ask it no more than needed
        bool IsUsingThePornDb { get; }
    }

    public class MetadataSourceSelector : IMetadataSourceSelector
    {
        // A dead server can take the full request timeout per site, so do not ask it again for every site of a library refresh
        private static readonly TimeSpan UnreachableCooldown = TimeSpan.FromMinutes(5);

        private readonly IConfigService _configService;
        private readonly Logger _logger;

        private long _skipWhisparrUntil;
        private volatile bool _isFallingBack;

        public MetadataSourceSelector(IConfigService configService, Logger logger)
        {
            _configService = configService;
            _logger = logger;
        }

        public bool IsUsingThePornDb => _configService.SiteMetadataProvider switch
        {
            SiteMetadataProvider.ThePornDb => true,
            SiteMetadataProvider.Whisparr => false,
            _ => _isFallingBack
        };

        public T Select<T>(Func<T> whisparr, Func<T> thePornDb)
        {
            switch (_configService.SiteMetadataProvider)
            {
                case SiteMetadataProvider.ThePornDb:
                    return thePornDb();
                case SiteMetadataProvider.Whisparr:
                    return whisparr();
                default:
                    return SelectAutomatic(whisparr, thePornDb);
            }
        }

        private T SelectAutomatic<T>(Func<T> whisparr, Func<T> thePornDb)
        {
            if (_configService.TpdbApiKey.IsNullOrWhiteSpace())
            {
                return whisparr();
            }

            if (DateTime.UtcNow.Ticks < Interlocked.Read(ref _skipWhisparrUntil))
            {
                return thePornDb();
            }

            try
            {
                var answer = whisparr();
                _isFallingBack = false;

                return answer;
            }
            catch (Exception ex) when (IsUnavailable(ex))
            {
                _isFallingBack = true;

                if (ex is not HttpException)
                {
                    Interlocked.Exchange(ref _skipWhisparrUntil, DateTime.UtcNow.Add(UnreachableCooldown).Ticks);
                }

                _logger.Warn("The Whisparr metadata server is not available ({0}), using ThePornDB instead", ex.Message);

                try
                {
                    return thePornDb();
                }
                catch (Exception notFound) when (notFound is SeriesNotFoundException || notFound is TpdbNotFoundException)
                {
                    // Only the first choice may say that something is gone, a refresh marks the site as deleted on a not found.
                    ExceptionDispatchInfo.Capture(ex).Throw();
                    throw;
                }
            }
        }

        private static bool IsUnavailable(Exception ex)
        {
            return ex switch
            {
                // A page of a hoster or proxy instead of the server
                UnexpectedHtmlContentException => true,
                HttpException httpException => httpException.Response.HasHttpServerError,
                WebException => true,
                HttpRequestException => true,
                _ => false
            };
        }
    }
}

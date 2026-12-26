using System;
using System.Net;
using NzbDrone.Core.Exceptions;

namespace NzbDrone.Core.MetadataSource.Tpdb
{
    public class TpdbApiKeyMissingException : NzbDroneClientException
    {
        public TpdbApiKeyMissingException()
            : base(HttpStatusCode.BadRequest, "A ThePornDB API key is required. Add one under Settings > Metadata Source.")
        {
        }
    }

    public class TpdbApiKeyRejectedException : NzbDroneClientException
    {
        public TpdbApiKeyRejectedException()
            : base(HttpStatusCode.BadRequest, "ThePornDB rejected the API key. Check it under Settings > Metadata Source.")
        {
        }
    }

    public class TpdbNotFoundException : NzbDroneClientException
    {
        public TpdbNotFoundException(string resource, string id)
            : base(HttpStatusCode.NotFound, "ThePornDB does not know {0} '{1}'.", resource, id)
        {
        }
    }

    /// <summary>
    /// The answer of ThePornDB is unusable or incomplete, so nothing may be changed based on it.
    /// </summary>
    public class TpdbInvalidAnswerException : NzbDroneClientException
    {
        public TpdbInvalidAnswerException(string message)
            : base(HttpStatusCode.ServiceUnavailable, message)
        {
        }

        public TpdbInvalidAnswerException(string message, Exception innerException)
            : base(HttpStatusCode.ServiceUnavailable, "{0}", innerException, message)
        {
        }
    }
}

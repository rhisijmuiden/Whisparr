using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Events;

namespace NzbDrone.Core.HealthCheck.Checks
{
    [CheckOn(typeof(SeriesAddedEvent))]
    [CheckOn(typeof(SeriesDeletedEvent))]
    [CheckOn(typeof(SeriesMovedEvent))]
    [CheckOn(typeof(SeriesEditedEvent))]
    [CheckOn(typeof(SeriesBulkEditedEvent))]
    public class SiteOutsideRootFolderCheck : HealthCheckBase
    {
        private readonly ISiteFolderMoveService _siteFolderMoveService;

        public SiteOutsideRootFolderCheck(ISiteFolderMoveService siteFolderMoveService, ILocalizationService localizationService)
            : base(localizationService)
        {
            _siteFolderMoveService = siteFolderMoveService;
        }

        public override HealthCheck Check()
        {
            var sites = _siteFolderMoveService.GetSitesOutsideRootFolders();

            if (sites.Empty())
            {
                return new HealthCheck(GetType());
            }

            var names = string.Join(", ", sites.Take(5).Select(s => s.Title));

            if (sites.Count > 5)
            {
                names += $" (+{sites.Count - 5})";
            }

            return new HealthCheck(GetType(),
                HealthCheckResult.Warning,
                HealthCheckReason.SiteOutsideRootFolder,
                _localizationService.GetLocalizedString(
                    "SiteOutsideRootFolderHealthCheckMessage",
                    new Dictionary<string, object>
                    {
                        { "count", sites.Count },
                        { "sites", names }
                    }),
                "#site-outside-root-folder");
        }
    }
}

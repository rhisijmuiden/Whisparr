using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.Localization;
using NzbDrone.Core.MediaFiles.WatchFolders;

namespace NzbDrone.Core.HealthCheck.Checks
{
    [CheckOn(typeof(ModelEvent<WatchFolder>))]
    public class WatchFolderCheck : HealthCheckBase
    {
        private readonly IWatchFolderService _watchFolderService;

        public WatchFolderCheck(IWatchFolderService watchFolderService, ILocalizationService localizationService)
            : base(localizationService)
        {
            _watchFolderService = watchFolderService;
        }

        public override HealthCheck Check()
        {
            var problems = _watchFolderService.All()
                                              .Where(w => w.Enabled)
                                              .Select(w => new { Folder = w, Problem = _watchFolderService.CheckAccess(w).Problem ?? _watchFolderService.GetPathConflict(w.Path, w.Id) })
                                              .Where(p => p.Problem != null)
                                              .ToList();

            if (!problems.Any())
            {
                return new HealthCheck(GetType());
            }

            var details = string.Join(", ", problems.Select(p => $"{p.Folder.Path} ({_localizationService.GetLocalizedString(p.Problem)})"));

            return new HealthCheck(GetType(),
                HealthCheckResult.Error,
                HealthCheckReason.WatchFolderProblem,
                _localizationService.GetLocalizedString("WatchFolderHealthCheckMessage", new Dictionary<string, object>
                {
                    { "folders", details }
                }));
        }
    }
}

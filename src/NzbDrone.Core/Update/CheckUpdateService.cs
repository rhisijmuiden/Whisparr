using System;
using NLog;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Configuration;

namespace NzbDrone.Core.Update
{
    public interface ICheckUpdateService
    {
        UpdatePackage AvailableUpdate();
        UpdateCheckResult LastResult { get; }
    }

    public class UpdateCheckResult
    {
        public DateTime CheckedAt { get; set; }
        public string Branch { get; set; }
        public UpdatePackage Package { get; set; }
        public string Error { get; set; }
    }

    public class CheckUpdateService : ICheckUpdateService
    {
        private readonly IUpdatePackageProvider _updatePackageProvider;
        private readonly IConfigFileProvider _configFileProvider;
        private readonly Logger _logger;

        public CheckUpdateService(IUpdatePackageProvider updatePackageProvider,
                                  IConfigFileProvider configFileProvider,
                                  Logger logger)
        {
            _updatePackageProvider = updatePackageProvider;
            _configFileProvider = configFileProvider;
            _logger = logger;
        }

        public UpdateCheckResult LastResult { get; private set; }

        public UpdatePackage AvailableUpdate()
        {
            var branch = _configFileProvider.Branch;

            try
            {
                var package = _updatePackageProvider.GetLatestUpdate(branch, BuildInfo.Version);

                LastResult = new UpdateCheckResult
                {
                    CheckedAt = DateTime.UtcNow,
                    Branch = branch,
                    Package = package
                };

                return package;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Update check against GitHub failed");

                LastResult = new UpdateCheckResult
                {
                    CheckedAt = DateTime.UtcNow,
                    Branch = branch,
                    Error = ex.Message
                };

                throw;
            }
        }
    }
}

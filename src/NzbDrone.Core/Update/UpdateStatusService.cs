using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Configuration;

namespace NzbDrone.Core.Update
{
    public interface IUpdateStatusService
    {
        UpdateStatus GetStatus();
        UpdateStatus CheckNow();
        UpdateStatus SaveSettings(UpdateChannel channel, bool updateAutomatically, string githubOwnerRepo);
    }

    public class UpdateStatus
    {
        public string CurrentVersion { get; set; }
        public string Branch { get; set; }
        public UpdateChannel Channel { get; set; }
        public string GithubOwnerRepo { get; set; }
        public bool UpdateAutomatically { get; set; }
        public UpdateMechanism UpdateMechanism { get; set; }
        public UpdateMechanism PackageUpdateMechanism { get; set; }
        public bool CanInstall { get; set; }
        public DateTime? LastChecked { get; set; }
        public bool UpdateAvailable { get; set; }
        public string LatestVersion { get; set; }
        public DateTime? LatestReleaseDate { get; set; }
        public string LatestFileName { get; set; }
        public List<string> LatestChanges { get; set; }
        public string ReleasesUrl { get; set; }
        public string Error { get; set; }
    }

    public class UpdateStatusService : IUpdateStatusService
    {
        private static readonly Regex OwnerRepoRegex = new Regex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})/[A-Za-z0-9._-]{1,100}$", RegexOptions.Compiled);

        private readonly ICheckUpdateService _checkUpdateService;
        private readonly IConfigFileProvider _configFileProvider;
        private readonly IDeploymentInfoProvider _deploymentInfoProvider;

        public UpdateStatusService(ICheckUpdateService checkUpdateService,
                                   IConfigFileProvider configFileProvider,
                                   IDeploymentInfoProvider deploymentInfoProvider)
        {
            _checkUpdateService = checkUpdateService;
            _configFileProvider = configFileProvider;
            _deploymentInfoProvider = deploymentInfoProvider;
        }

        public UpdateStatus GetStatus()
        {
            return Build(_checkUpdateService.LastResult);
        }

        public UpdateStatus CheckNow()
        {
            try
            {
                _checkUpdateService.AvailableUpdate();
            }
            catch (Exception)
            {
                // The error is kept on LastResult and shown in the UI.
            }

            return GetStatus();
        }

        public UpdateStatus SaveSettings(UpdateChannel channel, bool updateAutomatically, string githubOwnerRepo)
        {
            githubOwnerRepo = string.IsNullOrWhiteSpace(githubOwnerRepo)
                ? UpdateChannels.DefaultGithubOwnerRepo
                : githubOwnerRepo.Trim();

            if (!IsValidOwnerRepo(githubOwnerRepo))
            {
                throw new ArgumentException($"'{githubOwnerRepo}' is not a GitHub repository in the form owner/name.", nameof(githubOwnerRepo));
            }

            _configFileProvider.SaveConfigDictionary(new Dictionary<string, object>
            {
                { "Branch", UpdateChannels.ToBranch(channel) },
                { "UpdateAutomatically", updateAutomatically },
                { "GithubOwnerRepo", githubOwnerRepo }
            });

            // A different channel or repository makes the previous result meaningless.
            return CheckNow();
        }

        public static bool IsValidOwnerRepo(string value)
        {
            return value != null && OwnerRepoRegex.IsMatch(value);
        }

        private UpdateStatus Build(UpdateCheckResult result)
        {
            var branch = _configFileProvider.Branch;
            var ownerRepo = _configFileProvider.GithubOwnerRepo;
            var externalMechanism = _deploymentInfoProvider.IsExternalUpdateMechanism;

            var status = new UpdateStatus
            {
                CurrentVersion = BuildInfo.Version.ToString(),
                Branch = branch,
                Channel = UpdateChannels.FromBranch(branch),
                GithubOwnerRepo = ownerRepo,
                UpdateAutomatically = _configFileProvider.UpdateAutomatically,
                UpdateMechanism = _configFileProvider.UpdateMechanism,
                PackageUpdateMechanism = _deploymentInfoProvider.PackageUpdateMechanism,
                CanInstall = !externalMechanism &&
                             _configFileProvider.UpdateMechanism is UpdateMechanism.BuiltIn or UpdateMechanism.Script,
                ReleasesUrl = $"https://github.com/{ownerRepo}/releases"
            };

            // Only show a result that belongs to the channel that is selected now.
            if (result == null || !string.Equals(result.Branch, branch, StringComparison.OrdinalIgnoreCase))
            {
                return status;
            }

            status.LastChecked = result.CheckedAt;
            status.Error = result.Error;

            if (result.Package != null)
            {
                status.UpdateAvailable = true;
                status.LatestVersion = result.Package.DotNetVersion?.ToString();
                status.LatestReleaseDate = result.Package.ReleaseDate;
                status.LatestFileName = result.Package.FileName;
                status.LatestChanges = result.Package.Changes?.New ?? new List<string>();
            }

            return status;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using NLog;
using NzbDrone.Common.Cloud;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Http;
using NzbDrone.Core.Analytics;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Datastore;
using Semver;

namespace NzbDrone.Core.Update
{
    public interface IUpdatePackageProvider
    {
        UpdatePackage GetLatestUpdate(string branch, Version currentVersion);
        List<UpdatePackage> GetRecentUpdates(string branch, Version currentVersion, Version previousVersion = null);
    }

    public class GithubUpdatePackageProvider : IUpdatePackageProvider
    {
        private readonly IPlatformInfo _platformInfo;
        private readonly IAnalyticsService _analyticsService;
        private readonly IConfigFileProvider _configFileProvider;
        private readonly IMainDatabase _mainDatabase;
        private readonly IHttpClient _httpClient;
        private readonly IWhisparrCloudRequestBuilder _cloudRequestBuilder;
        private readonly Logger _logger;

        public GithubUpdatePackageProvider(
            IHttpClient httpClient,
            IAnalyticsService analyticsService,
            IPlatformInfo platformInfo,
            IMainDatabase mainDatabase,
            IConfigFileProvider configFileProvider,
            IWhisparrCloudRequestBuilder cloudRequestBuilder)
        {
            _platformInfo = platformInfo;
            _analyticsService = analyticsService;
            _configFileProvider = configFileProvider;
            _httpClient = httpClient;
            _mainDatabase = mainDatabase;
            _cloudRequestBuilder = cloudRequestBuilder;
            _logger = NzbDrone.Common.Instrumentation.NzbDroneLogger.GetLogger(this);
        }

        /// <summary>
        /// Gets the latest update package for the specified branch and current version.
        /// </summary>
        /// <param name="branch">The branch to check for updates (e.g., "v2", "v2-develop").</param>
        /// <param name="currentVersion">The current version of the application.</param>
        /// <returns>The latest UpdatePackage if an update is available; otherwise, null.</returns>
        public UpdatePackage GetLatestUpdate(string branch, Version currentVersion)
        {
            _logger.Info("Checking for latest update (branch: {0}, currentVersion: {1})", branch, currentVersion);
            var updates = GetRecentUpdates(branch, currentVersion);
            var latest = updates.OrderByDescending(u => u.DotNetVersion).FirstOrDefault();

            if (latest != null)
            {
                _logger.Info("Update found: {0} ({1})", latest.Version, latest.FileName);

                // Convert latest.Version (SemVersion) to .NET Version for comparison
                var latestDotNetVersion = latest.DotNetVersion;

                if (currentVersion >= latestDotNetVersion)
                {
                    _logger.Info("Current version '{0}' is up-to-date or newer than the latest available update '{1}'.",
                        currentVersion,
                        latestDotNetVersion);
                    return null;
                }

                return latest;
            }
            else
            {
                _logger.Warn("No update found from GitHub releases.");
                return null;
            }
        }

        /// <summary>
        /// Gets a list of recent update packages for the specified branch and current version.
        /// </summary>
        /// <param name="branch">The branch to check for updates (e.g., "v2", "v2-develop").</param>
        /// <param name="currentVersion">The current version of the application.</param>
        /// <param name="previousVersion">The previous version of the application (optional).</param>
        /// <returns>A list of recent UpdatePackage objects.</returns>
        public List<UpdatePackage> GetRecentUpdates(string branch, Version currentVersion, Version previousVersion = null)
        {
            var ownerRepo = _configFileProvider.GithubOwnerRepo;
            _logger.Info("Fetching recent updates from GitHub releases (branch: {0}, currentVersion: {1}, previousVersion: {2})",
                branch,
                currentVersion,
                previousVersion);

            var builder = _cloudRequestBuilder.GithubReleases.Create();
            builder.SetSegment("githubownerrepo", ownerRepo);
            builder.AddQueryParam("per_page", "25");

            var request = builder.Build();
            request.Headers.Add("User-Agent", $"Whisparr/{currentVersion}");
            _logger.Debug($"Requesting: {request.Url}");

            var response = _httpClient.Get(request);
            _logger.Debug($"GitHub API response: {response.StatusCode}, {response.Content?.Length ?? 0} bytes");

            var releases = JsonSerializer.Deserialize<List<GithubRelease>>(response.Content) ?? new List<GithubRelease>();

            var osAssetString = GetOsAssetString(OsInfo.Os);
            var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();

            var packages = new List<UpdatePackage>();

            // An unrecognised branch is treated as stable, so a bad value can never
            // fall through to offering pre-releases.
            var wantsPrerelease = UpdateChannels.IsTestBranch(branch);

            foreach (var release in releases)
            {
                if (release.draft)
                {
                    continue;
                }

                // Production installs only take full releases. Test installs take both:
                // a production release that is newer than the last test build is still
                // an update, otherwise test installs would get stuck behind production.
                var isPrerelease = release.prerelease ||
                                   release.tag_name.Contains("develop", StringComparison.OrdinalIgnoreCase);

                if (isPrerelease && !wantsPrerelease)
                {
                    _logger.Debug("Skipping pre-release {0} for production branch {1}.", release.tag_name, branch);
                    continue;
                }

                if (release.assets == null)
                {
                    _logger.Debug($"Release {release.tag_name} has no package assets, skipping.");
                    continue;
                }

                // Find the appropriate asset for this OS/architecture
                GithubAsset asset = null;

                if (OsInfo.Os == Os.Osx)
                {
                    // Prefer .tar.gz for macOS, fallback to .zip/.app
                    asset = release.assets.FirstOrDefault(a =>
                        a.name.Contains(osAssetString, StringComparison.OrdinalIgnoreCase) &&
                        HasArch(a.name, arch) &&
                        a.name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase));

                    if (asset == null)
                    {
                        asset = release.assets.FirstOrDefault(a =>
                            a.name.Contains(osAssetString, StringComparison.OrdinalIgnoreCase) &&
                            HasArch(a.name, arch) &&
                            (a.name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || a.name.EndsWith(".app", StringComparison.OrdinalIgnoreCase)));
                    }
                }
                else if (OsInfo.Os == Os.Windows)
                {
                    asset = release.assets.FirstOrDefault(a =>
                        a.name.Contains(osAssetString, StringComparison.OrdinalIgnoreCase) &&
                        HasArch(a.name, arch) &&
                        a.name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    // "linux" is a substring of "linux-musl", so a glibc install has to
                    // skip musl packages explicitly or it could install the wrong build.
                    var excludeMusl = OsInfo.Os != Os.LinuxMusl;

                    asset = release.assets.FirstOrDefault(a =>
                        a.name.Contains(osAssetString, StringComparison.OrdinalIgnoreCase) &&
                        HasArch(a.name, arch) &&
                        a.name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) &&
                        !(excludeMusl && a.name.Contains("musl", StringComparison.OrdinalIgnoreCase)));
                }

                if (asset == null)
                {
                    _logger.Debug("No asset found for release {0} matching OS asset string '{1}' and arch '{2}'",
                        release.tag_name,
                        osAssetString,
                        arch);
                    continue;
                }

                _logger.Debug($"Found update: {release.tag_name} - {asset.name}");
                var tag = release.tag_name.TrimStart('v');

                // Attempt to strip "what's new", as it's repetitive in our UI
                var body = release?.body != null
                    ? Regex.Replace(release.body, @"^## What's Changed\s*\r?\n", "", RegexOptions.Multiline)
                    : string.Empty;

                if (!TryParseReleaseVersion(tag, out var version))
                {
                    _logger.Warn("Could not parse semver from tag '{0}'. Skipping this release.", release.tag_name);
                    continue;
                }

                // Extract hash from digest or body if available
                var hash = string.Empty;
                if (!string.IsNullOrEmpty(asset.digest))
                {
                    hash = asset.digest.Replace("sha256:", "", StringComparison.OrdinalIgnoreCase);
                }

                packages.Add(new UpdatePackage
                {
                    Version = version,
                    ReleaseDate = release.published_at,
                    FileName = asset.name,
                    Url = asset.browser_download_url,
                    Changes = new UpdateChanges { New = new List<string> { body } },
                    Hash = hash,
                    Branch = branch
                });
            }

            _logger.Debug($"Total updates found: {packages.Count}");
            return packages;
        }

        /// <summary>
        /// Parses a release tag. Accepts semver tags ("2.3.0-develop.88") and the four-part
        /// tags this fork publishes ("2.3.0.4"), which become "2.3.0-release.4" so that
        /// <see cref="UpdatePackage.DotNetVersion"/> keeps the build number.
        /// </summary>
        public static bool TryParseReleaseVersion(string tag, out SemVersion version)
        {
            version = null;

            if (string.IsNullOrWhiteSpace(tag))
            {
                return false;
            }

            tag = tag.Trim().TrimStart('v', 'V');

            if (Version.TryParse(tag, out var dotNetVersion) && dotNetVersion.Revision >= 0)
            {
                version = SemVersion.ParsedFrom(dotNetVersion.Major,
                    dotNetVersion.Minor,
                    dotNetVersion.Build,
                    $"release.{dotNetVersion.Revision}");
                return true;
            }

            return SemVersion.TryParse(tag, SemVersionStyles.Any, out version);
        }

        // "x64" must not match "x86_64"-style names of other arches, and "arm" must not
        // match "arm64": compare against the dot/dash separated parts of the asset name.
        private static bool HasArch(string assetName, string arch)
        {
            var parts = assetName.ToLowerInvariant().Split('.', '-', '_');
            return parts.Contains(arch);
        }

        /// <summary>
        /// Maps the OsInfo.Os enum to the asset string prefix used in GitHub release asset names.
        /// </summary>
        /// <param name="os">The OsInfo.Os enum value.</param>
        /// <returns>The asset string prefix (e.g., "win", "linux-musl").</returns>
        private static string GetOsAssetString(Os os)
        {
            switch (os)
            {
                case Os.Windows:
                    return "win";
                case Os.LinuxMusl:
                    return "linux-musl";
                case Os.Linux:
                    return "linux";
                case Os.Osx:
                    return "osx";
                case Os.Bsd:
                    return "freebsd";
                default:
                    throw new ArgumentOutOfRangeException(nameof(os), os, null);
            }
        }

        internal class GithubRelease
        {
            /// <summary>The tag name of the release.</summary>
            public string tag_name { get; set; }

            /// <summary>Whether GitHub marked this release as a pre-release.</summary>
            public bool prerelease { get; set; }

            /// <summary>Whether the release is still a draft.</summary>
            public bool draft { get; set; }

            /// <summary>The body/description of the release.</summary>
            public string body { get; set; }

            /// <summary>The publication date/time of the release.</summary>
            public DateTime published_at { get; set; }

            /// <summary>The list of assets (packages) associated with the release.</summary>
            public List<GithubAsset> assets { get; set; }
        }

        /// <summary>Represents an asset in a GitHub release.</summary>
        internal class GithubAsset
        {
            /// <summary>The name of the asset file.</summary>
            public string name { get; set; }

            /// <summary>The digest (sha256 hash) of the asset.</summary>
            public string digest { get; set; }

            /// <summary>The download URL of the asset.</summary>
            public string browser_download_url { get; set; }
        }
    }
}

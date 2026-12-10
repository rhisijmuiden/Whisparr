using System;

namespace NzbDrone.Core.Update
{
    public enum UpdateChannel
    {
        Production = 0,
        Test = 1
    }

    /// <summary>
    /// The fork has two release channels. Production installs follow full GitHub releases
    /// (built from the v2 branch), test installs also take pre-releases (built from v2-develop).
    /// The channel is stored as Whisparr's existing "Branch" setting so the upstream update
    /// code keeps working unchanged.
    /// </summary>
    public static class UpdateChannels
    {
        public const string DefaultGithubOwnerRepo = "rhisijmuiden/Whisparr";
        public const string ProductionBranch = "v2";
        public const string TestBranch = "v2-develop";

        public static bool IsTestBranch(string branch)
        {
            return branch != null && branch.Contains("develop", StringComparison.OrdinalIgnoreCase);
        }

        public static UpdateChannel FromBranch(string branch)
        {
            return IsTestBranch(branch) ? UpdateChannel.Test : UpdateChannel.Production;
        }

        public static string ToBranch(UpdateChannel channel)
        {
            return channel == UpdateChannel.Test ? TestBranch : ProductionBranch;
        }
    }
}

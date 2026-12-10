using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.MediaFiles.VideoHash
{
    public class ComputeVideoHashesCommand : Command
    {
        public override bool SendUpdatesToClient => true;
    }
}

using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Movies
{
    public class RefreshMoviesCommand : Command
    {
        public override bool SendUpdatesToClient => true;

        public override bool UpdateScheduledTask => true;

        public override bool IsLongRunning => true;

        public override string CompletionMessage => "Completed";
    }
}

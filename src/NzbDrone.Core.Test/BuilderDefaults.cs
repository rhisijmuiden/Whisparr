using FizzWare.NBuilder;
using NUnit.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test
{
    // NBuilder numbers enums and booleans as well, which would make every other episode of a list a movie
    [SetUpFixture]
    public class BuilderDefaults
    {
        [OneTimeSetUp]
        public void KeepEpisodesScenes()
        {
            BuilderSetup.DisablePropertyNamingFor<Episode, EpisodeItemType>(e => e.ItemType);
            BuilderSetup.DisablePropertyNamingFor<Series, bool>(s => s.MoviesOnly);
        }
    }
}

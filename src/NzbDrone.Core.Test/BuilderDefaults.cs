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
            BuilderSetup.DisablePropertyNamingFor<Series, string>(s => s.PerformerId);
            BuilderSetup.DisablePropertyNamingFor<Episode, int>(e => e.SiteId);
            BuilderSetup.DisablePropertyNamingFor<Episode, string>(e => e.SiteTitle);
        }
    }
}

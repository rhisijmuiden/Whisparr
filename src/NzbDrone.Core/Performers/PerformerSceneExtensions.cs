using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Performers
{
    public static class PerformerSceneExtensions
    {
        /// <summary>
        /// Picks one of the rows of a single scene: the one with a file, then the one in the folder of a performer.
        /// </summary>
        public static Episode PreferPerformerFolder(this IEnumerable<Episode> sameScene)
        {
            return sameScene.OrderByDescending(e => e.HasFile)
                            .ThenByDescending(e => e.IsPerformerScene && e.Monitored)
                            .ThenBy(e => e.IsPerformerScene)
                            .ThenBy(e => e.SeriesId)
                            .FirstOrDefault();
        }

        /// <summary>
        /// A scene of a followed performer can also be below its site. Anything that looks for the one scene that fits needs it once.
        /// </summary>
        public static List<Episode> WithoutDoubles(this List<Episode> scenes)
        {
            var performerScenes = scenes.Where(e => e.IsPerformerScene && e.TvdbId > 0).Select(e => e.TvdbId).ToHashSet();

            if (performerScenes.Count == 0)
            {
                return scenes;
            }

            var single = scenes.Where(e => !performerScenes.Contains(e.TvdbId)).ToList();

            single.AddRange(scenes.Where(e => performerScenes.Contains(e.TvdbId))
                                  .GroupBy(e => e.TvdbId)
                                  .Select(g => g.PreferPerformerFolder()));

            return single;
        }
    }
}

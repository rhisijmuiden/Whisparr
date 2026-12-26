using System.Collections.Generic;
using System.Linq;

namespace NzbDrone.Core.Tv
{
    public enum EpisodeItemType
    {
        Scene = 0,
        Movie = 1
    }

    public static class EpisodeItemTypeExtensions
    {
        public static List<Episode> Scenes(this IEnumerable<Episode> episodes)
        {
            return episodes?.Where(e => !e.IsMovie).ToList() ?? new List<Episode>();
        }

        public static List<Episode> Movies(this IEnumerable<Episode> episodes)
        {
            return episodes?.Where(e => e.IsMovie).ToList() ?? new List<Episode>();
        }
    }
}

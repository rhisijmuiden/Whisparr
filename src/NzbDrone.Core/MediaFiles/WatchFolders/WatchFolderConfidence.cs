using NzbDrone.Core.Movies;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    /// <summary>
    /// How sure an auto-import match is, 0-100: the weakest of how the site and how the scene were found.
    /// </summary>
    public static class WatchFolderConfidence
    {
        public static int Score(string siteMatchedBy, string sceneMatchedBy)
        {
            return System.Math.Min(SiteScore(siteMatchedBy), SceneScore(sceneMatchedBy));
        }

        public static int SiteScore(string matchedBy)
        {
            if (matchedBy == null)
            {
                return 80;
            }

            if (matchedBy.StartsWith("Folder:") || matchedBy.StartsWith("AutoAdded:"))
            {
                return 85;
            }

            switch (matchedBy)
            {
                case "FileName":
                case "ExternalId":
                case "Hash":
                case "Learned":
                    return 100;
                case "SceneTitle":
                    return 90;
                case "Performers":
                    return 80;
                default:
                    return 80;
            }
        }

        /// <summary>
        /// Found by likeness only. Fine for a scene without a file, not for replacing one.
        /// Different movies can have the same title, so a movie title counts as well.
        /// </summary>
        public static bool IsUncertainScene(string matchedBy)
        {
            return matchedBy is "TitleWords" or "Performers" or "PerformersPartial" or MovieMatch.ByTitle;
        }

        public static int SceneScore(string matchedBy)
        {
            switch (matchedBy)
            {
                case "ExternalId":
                case "Hash":
                case MovieMatch.ByHash:
                    return 100;
                case "Parsed":
                    return 95;
                case "DatePerformers":
                case MovieMatch.ByTitle:
                    return 90;
                case "Title":
                    return 85;
                case "Performers":
                case "TitleWords":
                    return 80;
                case "PerformersPartial":
                    return 75;
                case "StashDbSearch":
                    return 70;
                default:
                    return 80;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;

namespace NzbDrone.Core.MediaFiles.WatchFolders
{
    public static class WatchFolderCleanup
    {
        // Left behind by collections and safe to remove together with the folder once the videos are imported
        private static readonly HashSet<string> JunkExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".nfo", ".txt", ".jpg", ".jpeg", ".png", ".gif", ".webp", ".url", ".sfv", ".srr", ".nzb", ".md5", ".sha1", ".db", ".ds_store", ".torrent"
        };

        /// <summary>Removes a folder below root, and its parents, when only leftovers are left in it.</summary>
        public static void RemoveEmptyFolders(IDiskProvider diskProvider, Logger logger, string root, string folder)
        {
            var current = folder;

            while (current.IsNotNullOrWhiteSpace() && root.IsParentPath(current))
            {
                try
                {
                    if (!Directory.Exists(current))
                    {
                        current = Path.GetDirectoryName(current);
                        continue;
                    }

                    if (Directory.EnumerateDirectories(current).Any())
                    {
                        return;
                    }

                    var leftovers = Directory.EnumerateFiles(current).ToList();

                    if (leftovers.Any(f => !JunkExtensions.Contains(Path.GetExtension(f)) && !Path.GetFileName(f).Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)))
                    {
                        return;
                    }

                    if (leftovers.Sum(f => new FileInfo(f).Length) > 50L * 1024 * 1024)
                    {
                        return;
                    }

                    logger.Debug("Removing emptied watch folder subfolder '{0}'", current);
                    diskProvider.DeleteFolder(current, true);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    logger.Debug(ex, "Could not remove '{0}'", current);
                    return;
                }

                current = Path.GetDirectoryName(current);
            }
        }
    }
}

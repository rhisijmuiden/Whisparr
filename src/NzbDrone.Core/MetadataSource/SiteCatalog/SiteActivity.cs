using System;

namespace NzbDrone.Core.MetadataSource.SiteCatalog
{
    public enum SiteActivityStatus
    {
        Unknown = 0,
        Active = 1,
        Ended = 2
    }

    public static class SiteActivity
    {
        public const int DefaultEndedAfterMonths = 6;

        /// <summary>
        /// ThePornDB has no "ended" flag, so a site counts as ended when the metadata says so or when
        /// its newest scene is older than the chosen number of months. Sites we have not checked yet are unknown.
        /// </summary>
        public static SiteActivityStatus GetStatus(SiteCatalogEntry entry, int endedAfterMonths, DateTime now)
        {
            if (entry.MetadataEnded)
            {
                return SiteActivityStatus.Ended;
            }

            if (!entry.DetailsUpdatedAt.HasValue || !entry.LastRelease.HasValue)
            {
                return SiteActivityStatus.Unknown;
            }

            var months = Math.Clamp(endedAfterMonths, 1, 120);

            // A release date in the future (pre-announced scene) still means the site is active
            return entry.LastRelease.Value < now.AddMonths(-months) ? SiteActivityStatus.Ended : SiteActivityStatus.Active;
        }
    }
}

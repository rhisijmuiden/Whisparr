namespace NzbDrone.Core.MetadataSource
{
    public enum SiteMetadataProvider
    {
        // Whisparr server first, ThePornDB when that server is down
        Automatic = 0,
        Whisparr = 1,
        ThePornDb = 2
    }
}

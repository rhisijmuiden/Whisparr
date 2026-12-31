using System;
using System.Collections.Generic;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Movies
{
    /// <summary>
    /// A movie as ThePornDB knows it, not necessarily in the library.
    /// </summary>
    public class MovieInfo
    {
        public int TpdbId { get; set; }
        public string Title { get; set; }
        public string Overview { get; set; }
        public DateTime? ReleaseDate { get; set; }
        public int? Year => ReleaseDate?.Year;

        // Minutes, 0 when unknown
        public int Runtime { get; set; }
        public int StudioTpdbId { get; set; }
        public string StudioTitle { get; set; }
        public string StudioShortName { get; set; }
        public List<string> Genres { get; set; } = new List<string>();
        public List<Actor> Performers { get; set; } = new List<Actor>();
        public List<MediaCover.MediaCover> Images { get; set; } = new List<MediaCover.MediaCover>();

        public override string ToString()
        {
            return $"[{TpdbId}] {Title} ({Year})";
        }
    }
}

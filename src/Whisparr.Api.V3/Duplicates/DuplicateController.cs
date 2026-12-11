using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.Tv;
using Whisparr.Http;

namespace Whisparr.Api.V3.Duplicates
{
    [V3ApiController("duplicate")]
    public class DuplicateController : Controller
    {
        private readonly IDuplicateCleanupService _duplicateCleanupService;
        private readonly ISeriesService _seriesService;
        private readonly IEpisodeService _episodeService;

        public DuplicateController(IDuplicateCleanupService duplicateCleanupService, ISeriesService seriesService, IEpisodeService episodeService)
        {
            _duplicateCleanupService = duplicateCleanupService;
            _seriesService = seriesService;
            _episodeService = episodeService;
        }

        [HttpGet]
        [Produces("application/json")]
        public List<DuplicateGroupResource> GetDuplicates()
        {
            // Each group lists the file that is kept (largest) first, followed by the smaller or identical copies.
            var groups = _duplicateCleanupService.GetPlan()
                                                 .Select(g => new { g.Match, g.Savings, Keep = g.Keep, Files = new[] { g.Keep }.Concat(g.Remove).ToList() })
                                                 .ToList();
            var series = _seriesService.GetSeries(groups.SelectMany(g => g.Files).Select(f => f.SeriesId).Distinct())
                                       .ToDictionary(s => s.Id);

            // One query for all involved sites instead of one per file.
            var fileIds = groups.SelectMany(g => g.Files).Select(f => f.Id).ToHashSet();
            var episodesByFile = _episodeService.GetEpisodesBySeries(series.Keys.ToList())
                                                .Where(e => fileIds.Contains(e.EpisodeFileId))
                                                .GroupBy(e => e.EpisodeFileId)
                                                .ToDictionary(g => g.Key, g => g.ToList());

            return groups.Select(g => new DuplicateGroupResource
            {
                OsHash = g.Keep.OsHash,
                Size = g.Keep.Size,
                Match = g.Match,
                Savings = g.Savings,
                Files = g.Files.Select(f =>
                {
                    series.TryGetValue(f.SeriesId, out var site);

                    return new DuplicateFileResource
                    {
                        Id = f.Id,
                        Keep = f.Id == g.Keep.Id,
                        SeriesId = f.SeriesId,
                        SeriesTitle = site?.Title,
                        TitleSlug = site?.TitleSlug,
                        RelativePath = f.RelativePath,
                        Path = site == null ? f.RelativePath : global::System.IO.Path.Combine(site.Path, f.RelativePath),
                        Size = f.Size,
                        DateAdded = f.DateAdded,
                        Quality = f.Quality?.Quality?.Name,
                        Episodes = episodesByFile.GetValueOrDefault(f.Id, new List<NzbDrone.Core.Tv.Episode>())
                                                  .Select(e => new DuplicateEpisodeResource { Id = e.Id, Title = e.Title, AirDate = e.AirDate })
                                                  .ToList()
                    };
                }).ToList()
            }).ToList();
        }
    }

    public class DuplicateGroupResource
    {
        public string OsHash { get; set; }
        public long Size { get; set; }
        public DuplicateCleanupMatch Match { get; set; }
        public long Savings { get; set; }
        public List<DuplicateFileResource> Files { get; set; }
    }

    public class DuplicateFileResource
    {
        public int Id { get; set; }
        public bool Keep { get; set; }
        public int SeriesId { get; set; }
        public string SeriesTitle { get; set; }
        public string TitleSlug { get; set; }
        public string RelativePath { get; set; }
        public string Path { get; set; }
        public long Size { get; set; }
        public DateTime DateAdded { get; set; }
        public string Quality { get; set; }
        public List<DuplicateEpisodeResource> Episodes { get; set; }
    }

    public class DuplicateEpisodeResource
    {
        public int Id { get; set; }
        public string Title { get; set; }
        public string AirDate { get; set; }
    }
}

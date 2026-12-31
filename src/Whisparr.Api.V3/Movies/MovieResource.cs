using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MetadataSource.SiteCatalog;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Tv;
using Whisparr.Http.REST;

namespace Whisparr.Api.V3.Movies
{
    /// <summary>
    /// A complete movie. The id is its episode id, 0 when it is not in the library.
    /// </summary>
    public class MovieResource : RestResource
    {
        public int TpdbId { get; set; }
        public string Title { get; set; }
        public int? Year { get; set; }
        public DateOnly? ReleaseDate { get; set; }
        public string Overview { get; set; }

        // Minutes, 0 when unknown
        public int Runtime { get; set; }
        public int StudioId { get; set; }
        public string StudioTitle { get; set; }
        public string StudioTitleSlug { get; set; }
        public int StudioTpdbId { get; set; }
        public List<MoviePerformerResource> Performers { get; set; } = new List<MoviePerformerResource>();
        public List<MediaCover> Images { get; set; } = new List<MediaCover>();
        public bool Monitored { get; set; }
        public bool HasFile { get; set; }
        public int EpisodeFileId { get; set; }
        public string Path { get; set; }
        public long SizeOnDisk { get; set; }
        public string QualityName { get; set; }
        public bool InLibrary { get; set; }
        public List<string> Genres { get; set; } = new List<string>();

        // ISO 639-1 codes when known
        public List<string> Languages { get; set; } = new List<string>();

        // "file" or "studio" (an indication, not a fact), null when the language is unknown
        public string LanguageSource { get; set; }
    }

    public class MoviePerformerResource
    {
        public string Name { get; set; }
        public string Image { get; set; }
    }

    public class AddMovieResource
    {
        public int TpdbId { get; set; }

        // Only used when the studio is not in the library yet
        public string RootFolderPath { get; set; }
        public int QualityProfileId { get; set; }
        public bool Monitored { get; set; } = true;
        public bool SearchForMovie { get; set; }
    }

    public class UpdateMovieResource
    {
        public bool Monitored { get; set; }
    }

    public static class MovieResourceMapper
    {
        public static MovieResource ToMovieResource(this Episode movie, NzbDrone.Core.Tv.Series studio, EpisodeFile file, string studioLanguage)
        {
            var fileLanguages = SiteCatalogService.NormalizeLanguages(file?.MediaInfo?.AudioLanguages);

            var resource = new MovieResource
            {
                Id = movie.Id,
                TpdbId = movie.TvdbId,
                Title = movie.Title,
                Year = movie.GetMovieYear(),
                ReleaseDate = movie.AirDateUtc.HasValue ? DateOnly.FromDateTime(movie.AirDateUtc.Value) : null,
                Overview = movie.Overview,
                Runtime = movie.Runtime,
                StudioId = movie.SeriesId,
                StudioTitle = MovieExtensions.CleanStudioName(studio?.Title),
                StudioTitleSlug = studio?.TitleSlug,
                StudioTpdbId = studio?.TvdbId ?? 0,
                Performers = MapPerformers(movie.Actors),
                Images = MapImages(movie.Images),
                Monitored = movie.Monitored,
                HasFile = movie.HasFile,
                EpisodeFileId = movie.EpisodeFileId,
                Path = file == null || studio == null || file.RelativePath.IsNullOrWhiteSpace() ? null : Path.Combine(studio.Path, file.RelativePath),
                SizeOnDisk = file?.Size ?? 0,
                QualityName = file?.Quality?.Quality?.Name,
                InLibrary = true,
                Genres = movie.Genres ?? new List<string>()
            };

            if (fileLanguages.Any())
            {
                resource.Languages = fileLanguages;
                resource.LanguageSource = "file";
            }
            else
            {
                SetStudioLanguage(resource, studioLanguage);
            }

            return resource;
        }

        public static MovieResource ToResource(this MovieInfo info, NzbDrone.Core.Tv.Series studio, string studioLanguage)
        {
            var resource = new MovieResource
            {
                TpdbId = info.TpdbId,
                Title = info.Title,
                Year = info.Year,
                ReleaseDate = info.ReleaseDate.HasValue ? DateOnly.FromDateTime(info.ReleaseDate.Value) : null,
                Overview = info.Overview,
                Runtime = info.Runtime,
                StudioId = studio?.Id ?? 0,
                StudioTitle = info.StudioTitle,
                StudioTitleSlug = studio?.TitleSlug,
                StudioTpdbId = info.StudioTpdbId,
                Performers = MapPerformers(info.Performers),
                Images = MapImages(info.Images),
                Genres = info.Genres ?? new List<string>()
            };

            SetStudioLanguage(resource, studioLanguage);

            return resource;
        }

        private static void SetStudioLanguage(MovieResource resource, string studioLanguage)
        {
            if (studioLanguage.IsNullOrWhiteSpace())
            {
                return;
            }

            resource.Languages = new List<string> { studioLanguage };
            resource.LanguageSource = "studio";
        }

        private static List<MoviePerformerResource> MapPerformers(IEnumerable<Actor> actors)
        {
            return actors?.Select(a => new MoviePerformerResource
            {
                Name = a.Name,
                Image = a.Images?.FirstOrDefault()?.RemoteUrl
            }).ToList() ?? new List<MoviePerformerResource>();
        }

        // The images are not kept on disk, so both addresses are the one at ThePornDB
        private static List<MediaCover> MapImages(IEnumerable<MediaCover> images)
        {
            return images?.Select(i => new MediaCover(i.CoverType, i.RemoteUrl) { Url = i.RemoteUrl }).ToList() ?? new List<MediaCover>();
        }
    }
}

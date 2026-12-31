export interface MoviePerformer {
  name: string;
  image?: string;
}

export interface MovieImage {
  coverType: string;
  url?: string;
  remoteUrl?: string;
}

interface Movie {
  // The episode id, 0 when the movie is not in the library
  id: number;
  tpdbId: number;
  title: string;
  year?: number;
  releaseDate?: string;
  overview?: string;
  runtime?: number;
  studioId?: number;
  studioTitle?: string;
  studioTitleSlug?: string;
  studioTpdbId?: number;
  performers?: MoviePerformer[];
  images?: MovieImage[];
  monitored: boolean;
  hasFile: boolean;
  episodeFileId?: number;
  path?: string;
  sizeOnDisk?: number;
  qualityName?: string;
  inLibrary: boolean;
  genres?: string[];
  // ISO 639-1 codes when known
  languages?: string[];
  // 'studio' is an indication based on the studio, not a fact
  languageSource?: 'file' | 'studio' | null;
}

export default Movie;

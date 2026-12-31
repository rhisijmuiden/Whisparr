# Complete movies and the ThePornDB metadata source

Design and API contract. UI text is English only (`en.json`).

## Why

Every video had to be a scene of a site, and all sites and scenes came from
`api.whisparr.com`. The Whisparr team announced (December 2026) that v2 and its metadata
server become read-only. So: (A) sites and scenes can come straight from ThePornDB, and
(B) a complete movie is a first class library item.

## A. Metadata source

Setting `SiteMetadataProvider` (Settings > Metadata Source), enum as camelCase string:

| Value | Behaviour |
| --- | --- |
| `automatic` (default) | Whisparr server first; ThePornDB when that server cannot be reached or answers with a server error (not on 404) and a ThePornDB key is set |
| `whisparr` | Whisparr server only (old behaviour) |
| `thePornDb` | ThePornDB only |

* `GET https://api.theporndb.net/{sites|scenes|movies}` with `Authorization: Bearer`, paged with
  `page`/`per_page`, answers `{ data: [], meta: { current_page, last_page, per_page, total } }`.
* HTTP 429 is retried after `Retry-After` (bounded number of tries and total wait).
* Measured live: `per_page` is at most 25; the site filter is `site_id`, unknown filters are ignored; a total never
  goes above 10000 (a list that large is refused, nobody can tell what is missing). Four requests per second is
  blocked after about 25, so requests are 0.8 seconds apart.
* Always send `orderBy=recently_released`. Without it pages overlap: one scene comes twice, another one never. When a list is
  still short, it is read once more in another order and with another page size before it is refused.
* **A scene list is all or nothing.** `RefreshEpisodeService` deletes scenes that are missing from the
  answer. If any page fails, or the number of scenes is lower than `meta.total`, throw; never return
  a partial list.
* **A scene with a file is never deleted by a refresh**, whatever the source answers. Its year stays too.
* ThePornDB costs one request per 25 scenes. While it is the source, a scheduled refresh asks for a site once
  a day, and once a week when the site had no new scene for 90 days. A manual refresh always asks.
* Every returned scene is checked to belong to the asked site, so an ignored query parameter can never
  put the scenes of the whole database in one site.

## B. Movies

A movie is an `Episode` row with `ItemType = Movie`, below the `Series` row of its studio. Download,
import, rename, quality, history and wanted therefore keep working for movies.

* `Episodes.ItemType` int not null default 0 (`Scene = 0`, `Movie = 1`).
* `Series.MoviesOnly` bool not null default false: the studio was added for its movies. A refresh updates
  the studio, but does not add scenes. Adding the site the normal way switches it off.
* ThePornDB ids of scenes and movies are separate number ranges: never look up an id without ItemType.
* A refresh of a site never touches or deletes its movies.
* A movie is monitored on its own. Wanted, calendar, RSS and searches include a monitored movie even when its
  studio is not monitored. Monitoring a site or a year, site searches and site statistics only concern scenes.
* `SeriesResource.moviesOnly` tells which studios are only there for their movies. `GET /series` returns them too,
  the UI hides them in the
  sites list and the search box, and still offers them as a new site. Deleting a site deletes its movies too, the
  dialog says how many.
* A movie without a studio at ThePornDB can't be added (400). A movie without a date gets season 1 and no year.
* All movies are refreshed weekly. A movie that is gone at ThePornDB stays in the library.
* Migration 228.

### API (`/api/v3`)

`MovieResource`:

```
{ id, tpdbId, title, year, releaseDate, overview, runtime, studioId, studioTitle, studioTitleSlug,
  studioTpdbId, performers: [{ name, image }], images: [{ coverType, url, remoteUrl }],
  monitored, hasFile, episodeFileId, path, sizeOnDisk, qualityName, inLibrary,
  genres: [string], languages: [string], languageSource }
```

`id` is the episode id, 0 when not in the library. `runtime` is in minutes. `images` has `poster` and/or
`screenshot`.

| Call | Meaning |
| --- | --- |
| `GET /movie` | All movies in the library |
| `GET /movie/{id}` | One movie, 404 when it is not a movie |
| `GET /movie/lookup?term=` | Search ThePornDB. `tpdb:123` looks up one id. 400 with a clear message without a key |
| `POST /movie` | `{ tpdbId, rootFolderPath, qualityProfileId, monitored, searchForMovie }` -> 201 MovieResource. 409 when already there. `rootFolderPath` and `qualityProfileId` are only used when the studio is new |
| `PUT /movie/{id}` | `{ monitored }` |
| `DELETE /movie/{id}?deleteFiles=false` | Removes the movie; an empty MoviesOnly studio goes with it |
| `POST /movie/refresh` | Refreshes metadata of all movies (command `RefreshMovies`) |

Searching for a download reuses `EpisodeSearch` with the movie id. The interactive search and manual import
use the existing episode calls; `EpisodeResource` gets `itemType` (`scene` / `movie`).

### Matching a file to a movie

Title words, year and studio from the file name, folder name as second try. Order: OSHASH at ThePornDB,
movies in the library, title search at ThePornDB. Automatic import needs the hash, or an exact normalised
title that fits one movie only and does not contradict the year (one year difference is fine) or the length of
the video (skipped when ThePornDB doesn't know it). A title of one word also needs the year, the studio or a known
length. A folder name, or a title followed by a performer (often one scene of the movie), needs more than the title
as well. A movie of unknown length with the same title keeps the match unsure. Volume and part numbers must be equal. Anything less goes to the review queue. The folder name only counts
when the file is the only video in it, and names with a scene date are never movies.

Answers of ThePornDB are kept in the metadata cache, a file that nobody knows is not asked about again for a day, and
after 3 failures in a row no movie is looked up for 5 minutes. Such files are tried again later.

Watch folder setting `importMovies` (default false): files that match no scene are tried as a movie, and a
matching movie is added automatically, with the root folder and quality profile of the watch folder. Movies are
tried before an unknown site is added, otherwise every movie would first pull in its studio with all scenes. An added
movie becomes monitored once its file is imported. A possible movie that is not in the library is only named in the
review queue: add it on the Movies page and retry. Candidates in the review queue have an `itemType`.
A scene file of a movies-only studio turns that studio into a site when the watch folder may add sites.

A match on title alone never replaces a movie file that is already in the library, because different movies can
share a title: that goes to the review queue. Only the video hash replaces a file automatically.

### Naming

`NamingConfig.MovieFormat`, default `{Movie Title} ({Release Year}) [{Quality Full}]`, below
`<studio folder>/Movies/`. Only used when renaming is on.

## C. Filters

The Movies page and the results of Add movie can be filtered on genre, language, studio, performer, quality, year and
length. Every genre, language, studio, performer and quality can be asked for (include) or left out (exclude).

### Data

* `Episodes.Genres` (migration 229, nullable list of strings): the names of the `tags` of a movie at ThePornDB, trimmed,
  without doubles (ignoring case), in the order of ThePornDB. Missing or odd values count as none. Scenes keep it empty.
* Movies that are already in the library get their genres from a refresh. The migration makes that refresh due at once.
* ThePornDB gives a movie no language. `languages` are lower case ISO 639-1 codes when known, otherwise the
  code as it came. `languageSource` tells where they come from:
  * `file`: the audio tracks of the file, without `und` and empty values.
  * `studio`: the language of the studio in the site catalog. An indication, not a fact.
  * `null`: unknown, `languages` is empty.
* `GET /movie` and `GET /movie/lookup` both give these fields. No list may cost one query per movie, and none may load the
  whole site catalog (over 100000 rows).

### Rules (in the browser)

* Between groups: and. Exclude always wins from include.
* Inside a group include means any of the chosen values; genres and performers can be switched to all of them.
* `unknown` can be chosen for genre, language and quality: movies without a value. A movie without a year or length falls
  outside a year or length range.
* Counts next to a value are the number of movies that have it with all other groups applied.
* The filter of the Movies page is remembered in the browser, the one of Add movie is not.
* Pressing a genre in the details of a movie starts over with only that genre.

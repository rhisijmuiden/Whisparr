# Folders of followed performers

Following a performer (Performers in the menu) makes one folder with the name of the performer. All their scenes, from every site, go in that folder. No sites are added.

## How it is stored

- The folder is a row in `Series` with `PerformerId` filled and a negative `TvdbId`, so refresh, search, import, rename and monitoring work as they do for a site. `Series.IsPerformer` tells them apart.
- Its scenes are `Episodes` with the real scene id in `TvdbId`, and `SiteId` and `SiteTitle` for the site. In file names `{Site Title}` is the site of the scene.
- The scenes come from ThePornDB (`performers/{id}/scenes`), so an API key is required (Settings > Metadata Source).
- The follow itself is still an import list (`TPDbPerformer`). Its setting `OwnFolder` is on by default, also for follows that existed before. With it off, the list adds sites as it used to.
- Migration 230.

## One scene, one place

A scene can be below a site and below one or more performers. It is wanted in only one of them (`PerformerSceneService.SettleDoubles`):

1. where the file already is;
2. otherwise in the folder of a monitored performer.

The other rows without a file are unmonitored. They are not monitored again when you unfollow the performer later.

## Matching releases

A release carries the name of the site. `PerformerSceneMatcher` needs the same date and site, and the title or a performer who is not male. Site and date alone are never enough.

## Unfollow

A folder with files stays and is unmonitored. An empty one is removed. Deleting the folder in the library also unfollows the performer.

## Cleaning up sites of earlier follows

The Performers page lists sites that are only there because of a follow: they do not monitor new scenes, and have nothing wanted or downloaded that is not in a performer folder. "Move and remove" moves the files with their subtitles, then removes the site. A site whose files could not all be moved stays. Nothing is removed without pressing the button.

# Media library

The **library** turns the video files of the indexed channels into a catalogue
of **movies and series** the way Plex or Emby do: file names (and their folders)
are parsed, the titles are looked up at one or more **metadata providers**, and
the result — title, year, overview, genres, rating, poster, backdrop, seasons
and episodes — is stored in MongoDB (database `TFM-LIBRARY`) and served from
there. Posters are cached on the server, so clients only ever talk to this API.

The library also keeps **playback progress** per file ("continue watching",
watched marks, next episode of a series) and lets a client **fix a wrong
identification** by hand.

Base path: `/api/v1/library`. Nothing here needs a Telegram session: the scan
only reads the MongoDB indexes and the providers. Playing a file does need one,
as usual.

---

## Setup

1. Enable the library and add at least one provider key in the **Config** page
   of the web UI (section *Media library*), or through
   [`PATCH /api/v1/config`](system-and-config.md#configuration):

   ```
   PATCH /api/v1/config
   {
     "libraryEnabled": true,
     "libraryLanguage": "es-ES",
     "libraryProviders": [
       { "id": "tmdb", "enabled": true, "apiKey": "…", "priority": 1 },
       { "id": "omdb", "enabled": true, "apiKey": "…", "priority": 2 }
     ]
   }
   ```

   | Provider | Id | Key | What it brings |
   | --- | --- | --- | --- |
   | The Movie Database | `tmdb` | free, [themoviedb.org/settings/api](https://www.themoviedb.org/settings/api) (v3 key or v4 read token) | Titles and overviews in the configured language, posters, backdrops, seasons, episodes with stills. **Recommended primary.** |
   | OMDb | `omdb` | free tier (1000 requests/day), [omdbapi.com/apikey.aspx](https://www.omdbapi.com/apikey.aspx) | IMDb data: rating, votes, English plot, poster, episode list. Its ids are IMDb ids. |

   Providers are asked in **priority order**; the first one that identifies a
   title with confidence wins, and the others **enrich** the item (IMDb rating
   from OMDb, images from TMDB…). Keys are returned masked by `GET /config`;
   send `apiKey` only to change it (empty string clears it).

2. Start a scan: `POST /api/v1/library/scan`. With `libraryAutoScan` on
   (default) every channel refresh also scans that channel's new files.

Until the library is enabled the catalogue endpoints answer
`503 library_disabled`. The watch-state endpoints always work.

Other settings: `libraryAutoScan`, `libraryIncludedChannels` (ids to scan;
empty means every indexed channel), `libraryExcludedChannels` (ids never
scanned, even when included), `libraryWatchedThreshold` (fraction of the
duration after which a file counts as watched, default `0.92`). The Config page
offers both channel lists as searchable pickers.

### Topics of a group with topics

In a group with topics the library can scan only some topics:
`libraryChannelTopics` is a list of `{ "channelId": 5, "topics": [7, 9] }`
(topic ids from `GET /api/v1/channels/{id}/topics`; `1` is "General"). A group
that is not listed, or is listed without topics, is scanned whole; a PATCH
replaces the whole list and drops the entries without topics.

The channel index keeps the topic of each file (`TopicId`) from the refresh.
The first refresh of a group with topics after this was added scans the whole
group once to learn the topic of the files it already had; later refreshes are
incremental again. A file whose topic is unknown (not refreshed yet, or
uploaded by the app) is always scanned. Run a scan after changing the topics:
files of a topic left out leave the library.

## Folder rules

A channel often mixes content: `Series/` next to `Cine/`, an `Extras/` folder
with trailers. **Folder rules** tell the scan what to expect under a folder:

```
PATCH /api/v1/config
{ "libraryFolderRules": [
    { "channelId": 1290586824, "path": "/Series/", "kind": "series" },
    { "channelId": 1290586824, "path": "/Cine/",   "kind": "movie" },
    { "channelId": 1290586824, "path": "/Extras/", "kind": "ignore" },
    { "channelId": 1417000000, "path": "/",        "kind": "series" }
] }
```

- A rule covers every subfolder; when several apply, the **longest path wins**.
  `/` is the whole channel, which is how you say "this channel is only series".
- `series`: every file is looked up as a series; one without a season/episode
  number lands in the review queue instead of becoming a movie.
- `movie`: every file is a movie, even if the name has something like `1x02`.
- `documentary`: each file is a movie or an episode, as its name says, and the
  title goes to the documentaries (see below). A folder named "Documentales",
  "Documentaries"... counts as this rule when no rule says otherwise.
- `ignore`: the files stay out of the library, no provider call is made.
- **A topic of a group with topics** takes a rule too: `{ "channelId": 5, "path": "/", "topicId": 7, "kind": "series" }`.
  - It decides every file of that topic, whatever its folder, and wins over the folder rules. The files of a group sit at its root, so this is how one topic is "series" and another "movies".
  - The file must know its topic: refresh the group once after updating.
  - A topic rule is told apart from the folder rules (same `channelId` and `/`) by its `topicId`.
  - `audiobook` on a topic makes each file a book, and "Parte 1"/"Parte 2" join.
  - The audiobook scan also honours `libraryChannelTopics`.
- Folders whose name is `Series`, `Serie`, `TV`, `Shows`, `Películas`,
  `Peliculas`, `Pelis`, `Cine`, `Movies` or `Films` are recognised **without a
  rule** (deepest folder name wins); an explicit rule overrides that.
- Changing or removing a rule makes the next scan re-decide the files under it,
  no `force` needed. Files identified by hand are never touched.

The body replaces the whole list. The Config page manages the same list with a
single-choice channel selector and a folder picker that lists the first three
levels of the channel (deeper folders are reached by searching).

### A folder that is one series

A `series` rule can also name **the** series: every video of the folder is then
an episode of it, whatever the files are called, and no title search is made.

```
PUT /api/v1/library/folders/series
{ "channelId": 1290586824, "path": "/Dark/", "provider": "tmdb", "providerId": "70523", "includeLocked": false }
-> { "videos": 26, "locked": 0, "rule": { … "title": "Dark", "year": 2017 }, "itemId": "66f1…", "scanStarted": true }

GET    /api/v1/library/folders?channelId=…&path=/Dark/           -> videos, files identified by hand and the rule
DELETE /api/v1/library/folders/series?channelId=…&path=/Dark/    -> removes the rule; each file is identified by its name again
```

- The rule is stored and the folder is scanned in the background: now, or after
  the running scan. Files added later are assigned by the next scan.
- The **season** comes from the name (`2x03`, `S02E03`) or from a subfolder
  (`Temporada 2`, `Season 02`, `2ª temporada`, `S2`, `2`; `Especiales` is
  season 0). Without either, it is the first one.
- The **episode** comes from the name: `2x03`, `Cap.203`, `Episodio 3`, or just a
  number (`03 - Title.mkv`, `Dark 03.mkv`, `03.mkv`). `203` is 2x03, unless the
  folder also has numbers below 100 without season: then the numbering runs
  across seasons and the episode counts of the provider tell which one it is.
- A file without an episode number, or with one the provider does not have, is
  linked to the series and listed for review.
- Files identified by hand are left alone; `includeLocked` reassigns them too.
  Ignored files stay ignored.
- `identify` on the series moves its folders to the new title.

The same fields (`provider`, `providerId`, `title`, `year`) are part of
`libraryFolderRules`. In a `PATCH`, a rule without `providerId` keeps the title
it has; an empty one clears it. Advertised as `library.seriesFolders` in the
`features` of `GET /api/mobile/capabilities`.

For a picker, list the folders of a channel (works with the library disabled):

```
GET /api/v1/library/channel-folders?channelId=1290586824
-> ["/Cine/", "/Series/", "/Series/Drama/", …]
```

## How files are identified

For each video file the parser extracts a title, a year and, for series, season
and episode from the file name and its folder (`Serie/Temporada 2/`,
`Title (2019)/`). It understands `S01E02`, `1x02`, the Spanish `Cap.102`
(= season 1, episode 02; `Cap.1012` = 10×12), `Temporada 1 Episodio 3`, and cuts
the title at quality/language tags (`1080p`, `BluRay`, `Castellano`, `Dual`…).
Files with names like `video_2023.mp4` fall back to the folder name.

Each distinct title is searched **once** (search results are cached for a
week) and the candidates are scored by title similarity and year:

| Score | `status` | Meaning |
| --- | --- | --- |
| ≥ 0.85 | `matched` | Confident. Appears in the library. |
| 0.60 – 0.85 | `review` | Best guess kept, but listed in the review queue. Also used when a series file has no episode number or the episode does not exist at the provider. |
| < 0.60 | `unmatched` | Not in the library. Retried on every scan (a new provider may know it). |
| – | `ignored` | Excluded by hand (trailers, extras). |

A **scan is incremental**: files already identified are not searched again
unless `force` is set or their name now reads differently (see below), files
that disappeared from the index are dropped, and anything the user identified
by hand (`locked`) is never touched. The same title found in several channels
is **one item** with several files. Movies and series left without files are
removed.

A channel that **leaves the library** takes its files with it: when its index
is dropped (`DELETE /channels/{id}/database`, or leaving it with
`deleteLocalDatabase`) its files, and the items left without files, go at once.
A scan of every channel also forgets the files of any channel that is no
longer indexed or chosen for the library. Audiobooks do the same, with their
listening progress.

### Name cleanup

Before parsing, file names, folder names and captions go through cleanup rules
(server feature `library.nameCleanup`). Web addresses starting with `www.` are
always removed. On top of that:

- `libraryCleanupPresets`: the built-in rules turned on, applied in this order.
  Defaults: `websites`, `channel-prefix`, `mentions`, `glued-quality`, `brackets`.

  | Id | Does | Example |
  | --- | --- | --- |
  | `websites` | Removes web addresses without `www.` | `Dune DonTorrent.com` → `Dune` |
  | `channel-prefix` | Removes `[Group]`, `{Group}`, `@channel -` at the start | `@PelisHD - Dune` → `Dune` |
  | `mentions` | Removes `@mentions` and `#hashtags` | `Dune #estreno` → `Dune` |
  | `leading-number` | Removes an order number at the start | `03 - Alien` → `Alien` |
  | `cut-parenthesis` | Cuts from the first parenthesis | `Dune (2021) Parte 1` → `Dune (2021)` |
  | `cut-bracket` | Cuts from the first bracket or brace | `Dune [Dual] extras` → `Dune` |
  | `cut-dash` | Cuts from ` - ` | `Alien - Grupo - Dual` → `Alien` |
  | `glued-quality` | Cuts at a quality glued to the title | `Atlantis1M1080` → `Atlantis1` |
  | `parentheses` | Removes what is in parentheses, except a year | `Up (Castellano) (2009)` → `Up (2009)` |
  | `brackets` | Removes what is in brackets or braces, except a year | `[HDO] Titanic [1080p]` → `Titanic` |

- `libraryCleanupRules`: the user's own regular expressions (.NET syntax, case
  ignored, 100 ms limit per name), applied in order after the built-in ones:
  `{ "pattern": "M\\d{3,4}.*", "mode": "remove", "replacement": "", "enabled": true }`.
  `remove` replaces the match with `replacement` (empty deletes it); `cut`
  drops the match and everything after it.

Rules that cut keep the year and the episode marker (`S01E02`, `1x02`,
`Cap.102`) found in what they drop. A `PATCH` with an invalid expression
answers `400`.

When the rules change, the next scan searches again every file whose title,
year, season or episode now reads differently. Manual identifications, ignored
files and folders assigned to a series are left alone.

Try rules before saving them:

```http
POST /api/v1/library/name-cleanup/test
{ "name": "Atlantis1M1080.www.newpct.com.mkv", "folderPath": "/Cine/",
  "presets": ["websites", "glued-quality"], "rules": [] }
-> { "cleaned": "Atlantis1",
     "steps": [ { "rule": "addresses", "result": "Atlantis1M1080" },
                { "rule": "glued-quality", "result": "Atlantis1" } ],
     "errors": [], "title": "Atlantis1", "year": null, "isSeries": false,
     "season": null, "episode": null, "episodeEnd": null, "source": "file" }
```

`presets` and `rules` default to the saved ones. `errors` lists the rules
(`custom:N`, 1-based) that cannot be used and why. Works with the library
disabled.

---

## Catalogue

### List items

### Documentaries

A documentary is still a movie or a series (its `kind`), identified like any
other, but it has its own section of the catalogue (server feature
`library.documentaries`). A title is a documentary (`isDocumentary` in the
items) when the provider gives it the genre "Documentary" (TMDB genre 99,
whatever the language: "Documental", "Documentaire"...), or when one of its
files is in a folder or topic whose rule is `documentary`.

- `kind=documentary` in `GET items`, `/random`, `/recent`, `/genres` and the
  smart lists keeps the documentaries; `movie` and `series` leave them out.
- `/stats` counts `movies` and `series` without them, and `documentaries`.

```
GET /api/v1/library/items
```

| Query | Default | Notes |
| --- | --- | --- |
| `kind` | – | `movie` or `series` (documentaries left out), or `documentary`. |
| `search` | – | Substring on title / original title (accents ignored). |
| `genre` | – | Exact genre name (see `/genres`). |
| `status` | – | `review` keeps only items with a file to review. |
| `includeHidden` | `false` | Items whose files all live in hidden channels are excluded unless this (or the server's *show hidden channels* setting) is on. |
| `minYear`, `maxYear` | – | Release year range (both included). |
| `minRating` | – | Minimum rating, 0–10. |
| `maxRuntime` | – | Maximum runtime in minutes (per episode for series). |
| `watch` | – | `unwatched` (nothing played), `inProgress` (started, not finished) or `watched`. |
| `duplicates` | `false` | Only titles with two files or more for the same movie or the same episode (feature `library.duplicates`; also in `/random` and the smart lists). |
| `sortBy` | `title` | `title`, `year`, `added`, `rating`, `lastPlayed`. |
| `sortDescending` | `false` | |
| `page`, `pageSize` | 1, 50 | |

```json
{
  "success": true,
  "data": [
    {
      "id": "66f1…", "kind": "series", "title": "Breaking Bad", "originalTitle": "Breaking Bad", "year": 2008,
      "overview": "…", "genres": ["Drama", "Crimen"], "rating": 8.9, "voteCount": 14000, "runtime": 45,
      "posterUrl": "http://host/api/v1/library/images/aHR0…?size=w342",
      "backdropUrl": "http://host/api/v1/library/images/aHR0…?size=w1280",
      "provider": "tmdb", "providerId": "1396", "imdbId": "tt0903747", "externalIds": { "tmdb": "1396", "imdb": "tt0903747" },
      "locked": false, "fileCount": 62, "channelIds": [1290586824], "seasonCount": 5, "addedAt": "2026-09-10T10:00:00Z",
      "watch": { "completed": false, "inProgress": true, "positionMs": 1250000, "durationMs": 2800000, "progress": 0.4464,
                 "episodesTotal": 62, "episodesWatched": 13, "lastPlayedAt": "2026-09-10T21:00:00Z" }
    }
  ],
  "page": { "page": 1, "pageSize": 50, "totalItems": 1, "totalPages": 1, "hasNext": false, "hasPrevious": false }
}
```

`posterUrl` / `backdropUrl` point at this server, which downloads and caches the
provider image on first request (`?size=` accepts `w92 w154 w185 w300 w342 w500
w780 w1280 original`; non-TMDB sources ignore it). See [Images](#images).

### Images

```
GET /api/v1/library/images/{key}?size=w342
```

Every image URL in the library DTOs (`posterUrl`, `backdropUrl`, season
`posterUrl`, episode `stillUrl`, candidate `posterUrl`) points here; `key` is
the provider URL in base64url and only the known image hosts (TMDB, IMDb/Amazon,
TheTVDB, over HTTPS) are accepted. Clients never talk to the provider.

- **Sizes**: `w92 w154 w185 w300 w342 w500 w780 w1280 original` (default
  `original`; anything else is `400`). Only TMDB images are resized; for other
  sources every size is the same file. Pick the size the view needs (the web
  app uses `w342` for grid posters, `w92` for the blurred placeholder, `w500`
  for the detail poster, `w300`/`w780` for episode stills and `w1280` for
  backdrops).
- **Cache**: the first request downloads the image (one download per image even
  when many clients ask at once, at most 6 downloads to the providers at the
  same time, 60 s timeout, only `image/*` responses up to 25 MB) and stores it
  in `datauser/library/images` (the persisted volume). Requests are answered
  from disk afterwards. The folder is kept under 2 GB by deleting the least
  recently served images. `GET/DELETE /api/v1/system/image-cache` report and
  clear it (`libraryImages`).
- **Prefetch**: when a scan ends, the posters of the items it touched are
  downloaded in the background (`w342` and `w92`, three at a time), so the
  grids open without waiting for the provider.
- **HTTP caching**: `200` responses carry `Cache-Control: private,
  max-age=31536000, immutable`, an `ETag` and `Last-Modified`; conditional
  requests (`If-None-Match` / `If-Modified-Since`) get `304`. A URL never
  changes content.
- **Errors**: `400 invalid_request` (unknown key, host or size), `404
  not_found` when the provider does not have it or cannot be reached right now
  (the server waits 10 minutes before asking the provider again for that
  image). Errors are `Cache-Control: no-store`, so the browser asks again.
- **Auth**: like every `/api/v1` route (web session cookie, API key, LAN
  bypass). The cookie makes it usable straight from `<img src>` in the web
  app; other clients add `?apiKey=` or the `X-Api-Key` header.

### Item detail

```
GET /api/v1/library/items/{id}
```

Everything above plus `tagline`, `status`, and:

- movies: `files[]` — the versions of the movie (each an `ApiLibraryFileDto`,
  see below, with its `watch` state), and `resume` (the file in progress, if any);
- series: `seasons[]` — only seasons that have files — each with `episodes[]`
  (`season`, `number`, `title`, `overview`, `stillUrl`, `airDate`, `runtime`,
  `rating`, `files[]`, `watch`, `completed`) and `episodesWatched`; `nextUp` —
  the episode in progress or the first unwatched one after the last watched;
  `resume` — its file when it is in progress.

With TMDB enabled (server feature `library.extras`) the detail also has:

| Field | Notes |
| --- | --- |
| `cast[]` | Main cast in billing order (up to 20): `personId`, `name`, `role` (`actor`), `character`, `profileUrl`, `episodeCount` (series: episodes they appear in, characters of every season). |
| `crew[]` | Movies: directors and writers (`role` `director` / `writer`, `job` such as `Screenplay, Novel`). Series: creators (`creator`). |
| `videos[]` | Trailers and teasers at YouTube or Vimeo, in the library language, Galician, Spanish, English and without language: `key`, `site`, `name`, `type`, `language` (ISO 639-1), `country`, `official`, `publishedAt`, `watchUrl` and `embedUrl` (YouTube through `youtube-nocookie.com`). The client picks the language it wants. |
| `collection` | Movies: the saga — `id`, `name`, `posterUrl`, `backdropUrl` and `owned` (its movies in the library). |
| `recommendations[]` | Titles of the library (same kind) that TMDB recommends for this one, in its order. |
| `certification`, `certificationCountry` | Age rating of the country of the library language (`es-ES` → `ES`), else the US one. |
| `missingSeasons[]` | Series: aired seasons without any file (`number`, `name`, `episodeCount`, `airDate`, `posterUrl`). |
| `missingEpisodeCount` | Series: aired episodes without a file, those of `missingSeasons` included. |

and each season has `missingEpisodes[]` (`season`, `number`, `title`, `airDate`)
and `airedEpisodeCount` — when the episodes of the season are known; specials
(season 0) are never counted as missing.

Items identified before these fields existed get them in the background: a
job asks TMDB for one title at a time (a few per second, never during a scan)
until every item has them. OMDb items are looked up at TMDB through their IMDb
id; those TMDB does not know are left without extras.

### People, sagas, up next and "surprise me"

```
GET /api/v1/library/people/{personId}          -> a person and the titles of the library they are in
GET /api/v1/library/collections/{collectionId} -> a saga, every movie of it, each with the library title when owned
GET /api/v1/library/up-next?limit=30            -> the next episode of each series being followed
GET /api/v1/library/random?kind=movie&genre=…   -> a title at random (404 when none passes the filters)
```

- **people**: `personId` is the TMDB id of the credits. Returns `name`,
  `profileUrl`, `biography` (English when there is none in the library
  language), `birthday`, `deathday`, `placeOfBirth`, `knownForDepartment` and
  `credits[]` — `item` (an item of the list above), `roles[]`, `character`,
  `job`, `episodeCount` — newest first. The TMDB part is cached for a week;
  without TMDB only the name, the photo and the titles are known.
- **collections**: `name`, `overview`, `posterUrl`, `backdropUrl`, `total`,
  `owned` and `parts[]` in release order (`providerId`, `title`, `year`,
  `releaseDate`, `overview`, `posterUrl`, `item` — null when not owned).
  Without TMDB, only the owned movies.
- **up-next**: series with a watched episode and nothing in progress (that is
  `continue`), most recently watched first; each entry is the file (with its
  `item`) of the first unwatched episode after the last watched one.
- **random**: takes the filters of `GET items` (`kind`, `genre`, `minYear`,
  `maxYear`, `minRating`, `maxRuntime`, `includeHidden`); `watch` defaults to
  `unwatched` (`any` for every title) and `exclude` is the id picked before, so
  "another one" gives another one.

An `ApiLibraryFileDto` carries the library view of a file (`channelId`,
`fileId`, `fileName`, `folderPath`, `status`, `confidence`, `matchSource`
(`auto`/`manual`), `locked`, `parsed`, `season`, `episode`) **and** the normal
[`ApiFileDto`](files.md) under `file`, with its `streamUrl`. Play it exactly
like any other channel file.

### Continue watching, recent, genres, stats

```
GET /api/v1/library/continue?limit=50        -> files in progress, most recent first (with their item when identified)
GET /api/v1/library/recent?kind=movie&limit=30
GET /api/v1/library/genres?kind=series       -> [{ name, count }]
GET /api/v1/library/stats                    -> settings summary, providers (masked keys), counts by status, last scan
```

`continue` and `stats` work even when the library is disabled: progress is
recorded for every video played, identified or not.

### Files and the review queue

```
GET /api/v1/library/files?status=review&channelId=&search=&kind=&rule=&page=&pageSize=
GET /api/v1/library/files/facets?status=review&search=&kind=&channelId=&rule=
GET /api/v1/library/files/{channelId}/{fileId}
```

`status`: `matched`, `review`, `unmatched`, `ignored`. Each file comes with its
`parsed` guess (`title`, `year`, `season`, `episode`, `isSeries`, `source`) and
the `item` it currently points at, which is what a client needs to offer a fix.

`status=matched` is where to look for a file that went to the wrong title with
confidence: the review queue does not have it. `search` looks in the file name, in
the title read from it and in the folder, so a folder path lists what each of its
files was taken for. `files/{channelId}/{fileId}` says it of one file (`404` when the
library does not have it).

Filters: `kind` is `series` or `movie`: the kind the file was identified as, else
the one its name suggests (an episode number makes it a series); anything else is a
`400`. `rule` is the path of a folder rule of `channelId` (a `400` without it) and
keeps the files that rule decides: a deeper rule takes its own files, as in a scan.

`files/facets` says, for a status and search, how many files each filter value keeps.
It takes the same filters, and each count applies the others but not its own (the
kinds of the chosen channel, the channels of the chosen kind), so a count is what
picking that value would show. `total` has no filter, `matching` every one:

```json
{
  "total": 42,
  "matching": 42,
  "kinds": [ { "value": "movie", "count": 30 }, { "value": "series", "count": 12 } ],
  "channels": [ { "channelId": 1290586824, "count": 40 }, { "channelId": 1417000000, "count": 2 } ],
  "rules": [ { "channelId": 1290586824, "path": "/Series/", "kind": "series", "title": null, "count": 12 } ]
}
```

Channels come with the most files first; rules, of every channel, only when they
decide some file.
Advertised as `library.fileFilters`.

---

## Scanning

```
POST /api/v1/library/scan          { "channelId": "1290586824", "force": false }   -> 202
GET  /api/v1/library/scan          -> state of the current / last scan (persisted across restarts)
DELETE /api/v1/library/scan        -> cancel

POST /api/v1/library/scan          only some folders, with what is below them
{ "folders": [ { "channelId": 1290586824, "path": "/Series/" }, { "channelId": 1417000000, "path": "/" } ], "force": false }
```

`folders` limits the scan to them (those of some folder rules, for example, which
apply as always); it goes without `channelId`, and an empty list is a `400`. A folder
inside another one is not scanned twice. The state has them in `folders`. Advertised
as `library.scanFolders`.

Omit `channelId` to scan the configured channels (`libraryIncludedChannels`, or
every indexed channel when empty, minus `libraryExcludedChannels`).
`409 already_running` while a scan is in progress.
The state carries `running`, `startedAt`, `finishedAt`, `channelsTotal`,
`channelsScanned`, `currentChannel`, `filesSeen`, `filesToProcess`,
`filesProcessed`, `filesNew`, `filesRemoved`, `matched`, `review`, `unmatched`,
`failed`, `cancelled` and `error`.

A scan first reads every channel index and compares it with the library; only new
files, unmatched ones and those under a changed folder rule are identified (all the
unlocked ones with `force`). `filesToProcess` is 0 until that is done; the progress
of the scan is then `filesProcessed / filesToProcess`. Files with the same title are
identified together, whatever their channel, and up to 8 titles at once, within the
request rate of each provider. The counts of the items found so far are updated every
20 seconds, so they show up before the scan ends.

`error` is set when the first provider rejects its key or runs out of quota, and the
scan stops there. When it happens to another provider, the scan goes on without it
and `error` says so.

---

## Fixing an identification

```
GET /api/v1/library/providers/search?q=Dune&kind=movie&year=1984
GET /api/v1/library/providers/search?imdbId=tt0087182
GET /api/v1/library/providers
```

Searches every enabled provider (or one, with `provider=tmdb`) and returns
candidates: `{ provider, providerId, kind, title, originalTitle, year, overview,
posterUrl, imdbId }`.

```
PUT    /api/v1/library/files/{channelId}/{fileId}/match   { "provider": "tmdb", "providerId": "841", "kind": "movie" }
PUT    /api/v1/library/files/{channelId}/{fileId}/match   { "provider": "tmdb", "providerId": "1396", "kind": "series", "season": 2, "episode": 5 }
DELETE /api/v1/library/files/{channelId}/{fileId}/match   -> back to unmatched (and locked)
POST   /api/v1/library/files/{channelId}/{fileId}/ignore  -> out of the library
DELETE /api/v1/library/files/{channelId}/{fileId}/ignore  -> back in; the next scan identifies it
PUT    /api/v1/library/items/{id}/identify                { "provider": "tmdb", "providerId": "841" }
POST   /api/v1/library/items/{id}/refresh                 -> re-download metadata and episodes
```

`PUT /api/v1/library/items/{id}/age` `{ "age": 12 }` (administrator) sets the
minimum age of a title by hand; `null` goes back to the TMDB ratings. The item
detail has `age` (the one used for users with an age limit; `null` when it is
not known, and then they do not see it) and `ageOverride`. Users only get the
titles they may see in every list, and their own progress (see
[Users](authentication.md#users)).

`match` assigns **one file**; `identify` moves **every file of an item** to
another title (the fix for "it picked the other movie with the same name"). Both
mark the result `locked` so scans leave it alone. `season` and `episode` are
required when matching a series file. Items that end up without files are
removed automatically.

---

## Playback progress

```
GET    /api/v1/library/watch/{channelId}/{fileId}            -> state or data: null
PUT    /api/v1/library/watch/{channelId}/{fileId}            { "positionMs": 1250000, "durationMs": 2800000, "completed": false }
DELETE /api/v1/library/watch/{channelId}/{fileId}            -> forget it
POST   /api/v1/library/watch/{channelId}/{fileId}/watched    -> mark watched
DELETE /api/v1/library/watch/{channelId}/{fileId}/watched    -> mark not watched, position reset
POST   /api/v1/library/items/{id}/watched                    { "season": 2 }   (body optional)
DELETE /api/v1/library/items/{id}/watched?season=2
GET    /api/v1/library/watch/history?limit=100               -> watched files, most recent first
```

Clients call `PUT` every few seconds while playing and once more when playback
stops. The file becomes `completed` when the position passes
`libraryWatchedThreshold` of the duration, or immediately when `completed: true`
is sent (the player reached the end). The state is **global** (one profile)
and keyed by channel and file, so it survives rescans and re-identifications.

Progress saved offline (capability `library.offline`) is sent later with
`"playedAt": "2026-12-10T21:30:00Z"`, the time it was played (a time in the
future counts as now). It becomes `lastPlayedAt`. When the saved progress is
newer, the position is kept; only `completed: true` still marks the file as
watched.

```json
{ "channelId": 1290586824, "fileId": "66f1…", "fileName": "…", "itemId": "66f2…", "season": 2, "episode": 5,
  "positionMs": 1250000, "durationMs": 2800000, "progress": 0.4464, "completed": false, "playCount": 0,
  "firstPlayedAt": "…", "lastPlayedAt": "…" }
```

## Sagas

`GET /api/v1/library/collections` (capability `library.sagas`) lists the sagas
of the library: TMDB collections with at least one of their movies in it, by
name, each with `owned` (movies in the library the user may see), `watched`,
`firstYear`, `lastYear` and the poster of the collection. Each one opens with
`GET /api/v1/library/collections/{id}` (every movie of the saga, owned or not).

## Lists

Every user has its own lists (capability `library.lists`): **Mi lista** (to
watch later, made the first time it is asked for; its id is `watchlist` or
`{user}:watchlist`), lists of its own and **smart lists** (a saved filter, always
up to date). A list only shows the titles its user may see (age limit, hidden
channels).

```
GET    /api/v1/library/lists                       -> its lists, Mi lista first, with count and posters
GET    /api/v1/library/lists/{id}                  -> one list with its titles (items)
POST   /api/v1/library/lists                       { "name": "Para el finde", "kind": "manual" }
POST   /api/v1/library/lists                       { "name": "Pelis sin ver", "kind": "smart",
                                                     "filter": { "kind": "movie", "watch": "unwatched", "genre": "Drama",
                                                                 "minYear": 1990, "maxYear": 1999, "minRating": 7, "maxRuntime": 120,
                                                                 "search": "", "sortBy": "rating", "sortDescending": true, "limit": 50 } }
PATCH  /api/v1/library/lists/{id}                  { "name"?, "filter"?, "removeWatched"? }
DELETE /api/v1/library/lists/{id}                  -> not Mi lista
PUT    /api/v1/library/lists/{id}/items/{itemId}   -> add a title (manual lists, at the end)
DELETE /api/v1/library/lists/{id}/items/{itemId}
PUT    /api/v1/library/lists/{id}/order            { "ids": [itemId, ...] }
PUT    /api/v1/library/lists/order                 { "ids": [listId, ...] }   (Mi lista stays first)
```

With `removeWatched` (on in Mi lista) a movie watched to the end leaves the
list by itself; series stay until they are taken out. The item detail has
`inWatchlist` and `inLists` (the manual lists that have it).


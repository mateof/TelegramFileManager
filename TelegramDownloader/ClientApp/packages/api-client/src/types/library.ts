// Media library (movies and series): /api/v1/library (mirrors Models/Api/LibraryDtos.cs and the
// string constants of Models/Library/LibraryModels.cs)
import type { PagedQuery } from '../http';
import type { LibraryCleanupRule, LibraryFolderRule, LibraryFolderRuleKind } from './config';
import type { ApiFileDto } from './files';

/** Kind of a library item. */
export const LibraryKind = {
  Movie: 'movie',
  Series: 'series'
} as const;

export type LibraryKind = (typeof LibraryKind)[keyof typeof LibraryKind];

/**
 * A section of the catalogue: the movies or the series (documentaries left
 * out), or the documentaries, movies and series (server feature
 * `library.documentaries`).
 */
export type LibrarySection = LibraryKind | 'documentary';

/** Identification status of a library file. */
export const LibraryFileStatus = {
  Matched: 'matched',
  Review: 'review',
  Unmatched: 'unmatched',
  Ignored: 'ignored'
} as const;

export type LibraryFileStatus = (typeof LibraryFileStatus)[keyof typeof LibraryFileStatus];

/** How a library file was identified. */
export const LibraryMatchSource = {
  Auto: 'auto',
  Manual: 'manual'
} as const;

export type LibraryMatchSource = (typeof LibraryMatchSource)[keyof typeof LibraryMatchSource];

/** Playback progress of one file. */
export interface ApiWatchStateDto {
  channelId: number;
  fileId: string;
  fileName: string | null;
  itemId: string | null;
  season: number | null;
  episode: number | null;
  positionMs: number;
  durationMs: number;
  /** 0-1 fraction of the duration already played. */
  progress: number;
  completed: boolean;
  playCount: number;
  /** ISO date. */
  firstPlayedAt: string;
  /** ISO date. */
  lastPlayedAt: string;
}

/** Watch state of a whole item (a movie or a series). */
export interface ApiWatchSummaryDto {
  /** Movie: watched. Series: every available episode watched. */
  completed: boolean;
  inProgress: boolean;
  /** Position of the most recently played file, when in progress. */
  positionMs: number;
  durationMs: number;
  progress: number;
  episodesTotal: number;
  episodesWatched: number;
  /** ISO date. */
  lastPlayedAt: string | null;
}

/** What the file name parser understood. */
export interface ApiParsedNameDto {
  title: string;
  year: number | null;
  season: number | null;
  episode: number | null;
  isSeries: boolean;
  source: string;
}

/** A channel video file as seen by the library. */
export interface ApiLibraryFileDto {
  channelId: number;
  fileId: string;
  fileName: string;
  folderPath: string;
  size: number;
  sizeText: string;
  /** `matched`, `review`, `unmatched` or `ignored`. */
  status: LibraryFileStatus | (string & {});
  confidence: number;
  /** `auto` or `manual`. */
  matchSource: LibraryMatchSource | (string & {});
  locked: boolean;
  parsed: ApiParsedNameDto;
  itemId: string | null;
  kind: LibraryKind | (string & {}) | null;
  season: number | null;
  episode: number | null;
  /** The regular file DTO, with its stream and download URLs. */
  file: ApiFileDto;
  watch: ApiWatchStateDto | null;
  /** The item the file belongs to. Present in flat lists (continue, review). */
  item: ApiLibraryItemDto | null;
  /** ISO date. */
  scannedAt: string;
  error: string | null;
}

/** A movie or a series of the library. */
export interface ApiLibraryItemDto {
  id: string;
  /** `movie` or `series`. */
  kind: LibraryKind | (string & {});
  /** In the documentaries, not in the movies or series (server feature `library.documentaries`; missing before). */
  isDocumentary?: boolean;
  title: string;
  originalTitle: string | null;
  year: number | null;
  overview: string | null;
  genres: string[];
  rating: number | null;
  voteCount: number | null;
  /** Minutes. */
  runtime: number | null;
  /** Absolute URL served by this server (cached copy of the provider image). */
  posterUrl: string | null;
  backdropUrl: string | null;
  provider: string;
  providerId: string;
  imdbId: string | null;
  externalIds: Record<string, string>;
  locked: boolean;
  fileCount: number;
  channelIds: number[];
  seasonCount: number;
  /** ISO date. */
  addedAt: string;
  watch: ApiWatchSummaryDto;
}

/** A library item with its files, seasons and what to play next. */
export interface ApiLibraryItemDetailDto extends ApiLibraryItemDto {
  tagline: string | null;
  status: string | null;
  /** Movies: the files (versions) of the movie. */
  files: ApiLibraryFileDto[];
  /** Series: seasons that have at least one file, with their episodes. */
  seasons: ApiLibrarySeasonDto[];
  /** Series: the episode to play next (the one in progress, or the first unwatched). */
  nextUp: ApiLibraryEpisodeDto | null;
  /** The file to resume, when something is in progress. */
  resume: ApiLibraryFileDto | null;
  /** Main cast, in billing order (TMDB only). Absent on servers without `library.extras`. */
  cast?: ApiLibraryCreditDto[];
  /** Directors and writers (movies) or creators (series). */
  crew?: ApiLibraryCreditDto[];
  /** Trailers and teasers in several languages; the client picks the one of its language. */
  videos?: ApiLibraryVideoDto[];
  /** Movies: the collection (saga) it belongs to. */
  collection?: ApiLibraryCollectionRefDto | null;
  /** Titles of this library TMDB recommends for this one. */
  recommendations?: ApiLibraryItemDto[];
  /** Age rating in the country of the library language (else the US one). */
  certification?: string | null;
  certificationCountry?: string | null;
  /** Minimum age used for users with an age limit (null: unknown, they do not see it). */
  age?: number | null;
  /** The age set by hand by the administrator. */
  ageOverride?: number | null;
  /** The manual lists of the user that have it (`library.lists`). */
  inLists?: string[];
  /** It is in "Mi lista" of the user. */
  inWatchlist?: boolean;
  /** Series: aired seasons with no file at all. */
  missingSeasons?: ApiLibraryMissingSeasonDto[];
  /** Series: aired episodes without a file. */
  missingEpisodeCount?: number;
}

/** Role of a person in a title. */
export type LibraryCreditRole = 'actor' | 'director' | 'writer' | 'creator';

/** A person of the cast or the crew of a title. */
export interface ApiLibraryCreditDto {
  /** TMDB person id: `GET /api/v1/library/people/{personId}`. */
  personId: string;
  name: string;
  role: LibraryCreditRole | (string & {});
  character: string | null;
  /** Crew: the jobs at TMDB (`Screenplay, Novel`). */
  job: string | null;
  profileUrl: string | null;
  /** Series: episodes the actor appears in. */
  episodeCount: number | null;
}

/** A trailer or teaser, hosted by YouTube or Vimeo. */
export interface ApiLibraryVideoDto {
  key: string;
  site: 'YouTube' | 'Vimeo' | (string & {});
  name: string | null;
  type: 'Trailer' | 'Teaser' | (string & {});
  /** ISO 639-1 of the audio, null when unknown. */
  language: string | null;
  country: string | null;
  official: boolean;
  /** ISO date. */
  publishedAt: string | null;
  /** The page of the video at the site. */
  watchUrl: string;
  /** The player to embed (YouTube without cookies until it plays). */
  embedUrl: string;
}

/** The collection (saga) of a movie. */
export interface ApiLibraryCollectionRefDto {
  /** TMDB collection id: `GET /api/v1/library/collections/{id}`. */
  id: string;
  name: string;
  posterUrl: string | null;
  backdropUrl: string | null;
  /** Movies of the collection in the library. */
  owned: number;
}

/** A collection (saga) with every movie of it, owned or not. */
export interface ApiLibraryCollectionDto {
  id: string;
  name: string;
  overview: string | null;
  posterUrl: string | null;
  backdropUrl: string | null;
  /** Movies of the collection (only the owned ones when TMDB is not available). */
  total: number;
  owned: number;
  /** In release order. */
  parts: ApiLibraryCollectionPartDto[];
}

export interface ApiLibraryCollectionPartDto {
  /** TMDB movie id. */
  providerId: string;
  title: string;
  year: number | null;
  /** ISO date. */
  releaseDate: string | null;
  overview: string | null;
  posterUrl: string | null;
  /** The movie in the library; null when it is not. */
  item: ApiLibraryItemDto | null;
}

/** A person and the titles of the library they are in. */
export interface ApiLibraryPersonDto {
  id: string;
  name: string;
  profileUrl: string | null;
  /** Null when TMDB is not available. */
  biography: string | null;
  /** ISO date. */
  birthday: string | null;
  /** ISO date. */
  deathday: string | null;
  placeOfBirth: string | null;
  /** `Acting`, `Directing`, `Writing`... */
  knownForDepartment: string | null;
  /** The titles of the library, newest first. */
  credits: ApiLibraryPersonCreditDto[];
}

export interface ApiLibraryPersonCreditDto {
  item: ApiLibraryItemDto;
  roles: (LibraryCreditRole | (string & {}))[];
  character: string | null;
  job: string | null;
  episodeCount: number | null;
}

/** A season of a series with no file. */
export interface ApiLibraryMissingSeasonDto {
  number: number;
  name: string | null;
  episodeCount: number | null;
  /** ISO date. */
  airDate: string | null;
  posterUrl: string | null;
}

/** An aired episode without a file. */
export interface ApiLibraryMissingEpisodeDto {
  season: number;
  number: number;
  title: string | null;
  /** ISO date. */
  airDate: string | null;
}

/** A season of a series. */
export interface ApiLibrarySeasonDto {
  number: number;
  name: string | null;
  overview: string | null;
  posterUrl: string | null;
  episodeCount: number | null;
  /** Episodes that have files, in order. */
  episodes: ApiLibraryEpisodeDto[];
  episodesWatched: number;
  /** Aired episodes without a file; empty when the episodes of the season are not known. */
  missingEpisodes?: ApiLibraryMissingEpisodeDto[];
  /** Episodes aired so far; null when not known. */
  airedEpisodeCount?: number | null;
}

/** An episode of a series. */
export interface ApiLibraryEpisodeDto {
  season: number;
  number: number;
  title: string | null;
  overview: string | null;
  stillUrl: string | null;
  /** ISO date. */
  airDate: string | null;
  runtime: number | null;
  rating: number | null;
  files: ApiLibraryFileDto[];
  /** Progress of the most recently played file of the episode. */
  watch: ApiWatchStateDto | null;
  completed: boolean;
}

/** A match candidate returned by a metadata provider search. */
export interface ApiProviderCandidateDto {
  provider: string;
  providerId: string;
  kind: LibraryKind | (string & {});
  title: string;
  originalTitle: string | null;
  year: number | null;
  overview: string | null;
  posterUrl: string | null;
  imdbId: string | null;
}

/** A metadata provider and how it is configured. */
export interface ApiLibraryProviderDto {
  id: string;
  name: string;
  website: string;
  keyUrl: string;
  requiresKey: boolean;
  supportsEpisodes: boolean;
  supportsImages: boolean;
  supportsLanguage: boolean;
  enabled: boolean;
  hasKey: boolean;
  /** Last characters of the key, for display. */
  apiKeyMasked: string | null;
  priority: number;
}

/** Provider settings as sent by a client (the key is optional: omit it to keep the current one). */
export interface LibraryProviderConfigDto {
  id: string;
  enabled?: boolean | null;
  apiKey?: string | null;
  priority?: number | null;
}

/** A channel folder (`/Series/`; `/` is the whole channel), with its subfolders. */
export interface ApiLibraryScanFolder {
  channelId: number;
  path: string;
}

/** State of the running or last library scan. */
export interface ApiLibraryScanStateDto {
  running: boolean;
  cancelled: boolean;
  /** ISO date. */
  startedAt: string | null;
  /** ISO date. */
  finishedAt: string | null;
  /** `all`, a channel id, or `folders` (of several channels). */
  scope: string;
  /** The folders it is limited to; null when it is not. Absent on older servers. */
  folders?: ApiLibraryScanFolder[] | null;
  force: boolean;
  channelsTotal: number;
  channelsScanned: number;
  currentChannel: string | null;
  filesSeen: number;
  /** Files that have to be identified; 0 until every channel index has been read. Absent on older servers. */
  filesToProcess?: number;
  filesProcessed?: number;
  filesNew: number;
  filesRemoved: number;
  matched: number;
  review: number;
  unmatched: number;
  failed: number;
  error: string | null;
}

/** Library settings and counters. */
export interface ApiLibraryStatsDto {
  enabled: boolean;
  language: string;
  autoScan: boolean;
  watchedThreshold: number;
  providers: ApiLibraryProviderDto[];
  /** True when at least one enabled provider has its key. */
  ready: boolean;
  /** Movies that are not documentaries. */
  movies: number;
  /** Series that are not documentaries. */
  series: number;
  /** Movies and series that are documentaries (server feature `library.documentaries`). */
  documentaries?: number;
  /** Files by status: matched, review, unmatched, ignored. */
  files: Record<string, number>;
  inProgress: number;
  scan: ApiLibraryScanStateDto | null;
}

/** A genre and how many items carry it. */
export interface ApiLibraryGenreDto {
  name: string;
  count: number;
}

/**
 * `GET /api/v1/library/files/facets`: how many files of a status each filter value keeps.
 * Each count applies the other filters sent, not its own.
 */
export interface ApiLibraryFileFacetsDto {
  /** Files of the status (and search), without filters. */
  total: number;
  /** Files with every filter sent. */
  matching: number;
  /** `series` and `movie` of the channel and rule sent: identified kind, else the one the name suggests. */
  kinds: { value: LibraryKind; count: number }[];
  /** Channels with files of the kind sent, most files first. */
  channels: { channelId: number; count: number }[];
  /** Folder rules of every channel that decide a file of the kind sent (the most specific rule of each file). */
  rules: { channelId: number; path: string; kind: LibraryFolderRuleKind; title: string | null; count: number }[];
}

// ----- request bodies -----

/** Body of `POST /api/v1/library/scan`. */
/** Body of POST /api/v1/library/name-cleanup/test. Omitted rules are the saved ones. */
export interface LibraryNameTestRequest {
  /** File name, extension included. */
  name: string;
  folderPath?: string | null;
  presets?: string[];
  rules?: LibraryCleanupRule[];
}

export interface ApiLibraryNameStepDto {
  /** `addresses` (always), a built-in rule id or `custom:N` (1-based). */
  rule: string;
  result: string;
}

/** What the library reads from a name after the cleanup rules. */
export interface ApiLibraryNameTestDto {
  cleaned: string;
  steps: ApiLibraryNameStepDto[];
  /** User rules that cannot be used (`custom:N`) and why. */
  errors: ApiLibraryNameStepDto[];
  title: string;
  year?: number | null;
  isSeries: boolean;
  season?: number | null;
  episode?: number | null;
  episodeEnd?: number | null;
  source: string;
}

export interface LibraryScanRequest {
  /** Scan only this channel. Omit for every channel with an index. */
  channelId?: string | null;
  /** Scan only these folders. Not together with `channelId`. */
  folders?: ApiLibraryScanFolder[];
  /** Re-identify files that were already matched automatically. Manual matches are never touched. */
  force?: boolean;
}

/** Body of `PUT /api/v1/library/files/{channelId}/{fileId}/match`. */
export interface LibraryMatchFileRequest {
  provider: string;
  providerId: string;
  /** `movie` or `series`. */
  kind: LibraryKind;
  season?: number | null;
  episode?: number | null;
}

/** A folder of a channel as the library sees it. */
export interface ApiLibraryFolderDto {
  channelId: number;
  path: string;
  /** Videos in the folder and its subfolders. */
  videos: number;
  /** How many of them were identified by hand. */
  locked: number;
  /** The rule of exactly this folder. */
  rule: LibraryFolderRule | null;
  /** The rule that applies, which may be the one of a parent folder. */
  effectiveRule: LibraryFolderRule | null;
  /** Only after assigning: the library item of the series. */
  itemId: string | null;
  /** Only after assigning: the files are being identified, or will be when the running scan ends. */
  scanStarted: boolean | null;
}

/** Body of `PUT /api/v1/library/folders/series`. */
export interface LibraryAssignFolderRequest {
  channelId: number;
  path: string;
  provider: string;
  providerId: string;
  /** Also reassign the files identified by hand. */
  includeLocked?: boolean;
}

/** Body of `PUT /api/v1/library/items/{id}/identify`. */
export interface LibraryIdentifyItemRequest {
  provider: string;
  providerId: string;
  /** Defaults to the item's current kind. */
  kind?: LibraryKind | null;
}

/** Body of `PUT /api/v1/library/watch/{channelId}/{fileId}`. */
export interface LibraryWatchUpdateRequest {
  positionMs: number;
  durationMs: number;
  /** Force the watched flag (e.g. the player reached the end). */
  completed?: boolean | null;
}

/** Body of `POST /api/v1/library/items/{id}/watched`. */
export interface LibraryItemWatchedRequest {
  /** Series: limit to one season. */
  season?: number | null;
}

// ----- queries -----

/** `sortBy` values of `GET /api/v1/library/items`. */
export type LibraryItemsSortBy = 'title' | 'year' | 'added' | 'rating' | 'lastPlayed';

/** `watch` filter of `GET /api/v1/library/items` and `/random`. */
export type LibraryWatchFilter = 'unwatched' | 'inProgress' | 'watched';

/** Filters shared by `GET /api/v1/library/items` and `/random` (server feature `library.extras`). */
export interface LibraryItemsFilters {
  minYear?: number;
  maxYear?: number;
  /** 0-10. */
  minRating?: number;
  /** Minutes (per episode for series). */
  maxRuntime?: number;
  watch?: LibraryWatchFilter;
  /** Only titles with two files or more for the same movie or episode. Server feature `library.duplicates`. */
  duplicates?: boolean;
}

/** Query of `GET /api/v1/library/items`. `sortBy`: `title` (default), `year`, `added`, `rating`, `lastPlayed`. */
export interface LibraryItemsQuery extends PagedQuery, LibraryItemsFilters {
  kind?: LibrarySection;
  search?: string;
  genre?: string;
  /** `review` keeps only items that have a file whose identification deserves a look. */
  status?: string;
  includeHidden?: boolean;
}

/** Query of `GET /api/v1/library/random`: `watch` defaults to `unwatched` (`any` for every title). */
export interface LibraryRandomQuery extends Omit<LibraryItemsFilters, 'watch'> {
  kind?: LibrarySection;
  genre?: string;
  includeHidden?: boolean;
  watch?: LibraryWatchFilter | 'any';
  /** The title picked before, so "another one" gives another one. */
  exclude?: string;
}

/** Query of `GET /api/v1/library/files`. */
export interface LibraryFilesQuery extends PagedQuery {
  status?: LibraryFileStatus;
  channelId?: number;
  /** In the file name and the title read from it; with `library.duplicates`, also in the folder. */
  search?: string;
  /** Identified kind, else the one the name suggests. Server feature `library.fileFilters`. */
  kind?: LibraryKind;
  /** Path of a folder rule of `channelId`: the files that rule decides. Server feature `library.fileFilters`. */
  rule?: string;
}

/** Query of `GET /api/v1/library/continue` and `/watch/history`. */
export interface LibraryLimitQuery {
  /** 1-500 (defaults: continue 50, history 100). */
  limit?: number;
  includeHidden?: boolean;
}

/** Query of `GET /api/v1/library/recent`. */
export interface LibraryRecentQuery {
  kind?: LibrarySection;
  /** 1-500 (default 30). */
  limit?: number;
  includeHidden?: boolean;
}

/** Query of `GET /api/v1/library/providers/search`. */
export interface LibraryProviderSearchQuery {
  q?: string;
  kind?: LibraryKind;
  year?: number;
  imdbId?: string;
  /** Provider id; omit to search every enabled provider. */
  provider?: string;
}

// ----- lists (`library.lists`) -----

/** `manual` (titles added by hand) or `smart` (a saved filter). */
export type LibraryListKind = 'manual' | 'smart';

/** What a title of a smart list must be. */
export interface LibraryListFilter {
  kind?: LibrarySection | null;
  genre?: string | null;
  search?: string | null;
  minYear?: number | null;
  maxYear?: number | null;
  minRating?: number | null;
  maxRuntime?: number | null;
  watch?: LibraryWatchFilter | null;
  /** Only titles with two files or more for the same movie or episode. Server feature `library.duplicates`. */
  duplicates?: boolean;
  sortBy?: LibraryItemsSortBy | null;
  sortDescending?: boolean;
  limit?: number | null;
}

/** A list of the user: "Mi lista" (`isWatchlist`), its own, or a smart one. */
export interface ApiLibraryListDto {
  id: string;
  name: string;
  kind: LibraryListKind;
  isWatchlist: boolean;
  /** Movies watched to the end leave the list. */
  removeWatched: boolean;
  filter?: LibraryListFilter | null;
  /** Titles it has now. */
  count: number;
  /** Posters of its first titles. */
  posters: string[];
  /** Only in `GET /lists/{id}`. */
  items?: ApiLibraryItemDto[] | null;
  updatedAt: string;
}

export interface LibraryListCreateRequest {
  name: string;
  kind?: LibraryListKind;
  filter?: LibraryListFilter;
  removeWatched?: boolean;
}

export interface LibraryListUpdateRequest {
  name?: string;
  filter?: LibraryListFilter;
  removeWatched?: boolean;
}

/** A saga of the library: a TMDB collection with movies in it (`library.sagas`). */
export interface ApiLibrarySagaDto {
  /** TMDB collection id: `GET /api/v1/library/collections/{id}`. */
  id: string;
  name: string;
  posterUrl?: string | null;
  backdropUrl?: string | null;
  /** Movies of the saga in the library. */
  owned: number;
  /** Of those, watched to the end. */
  watched: number;
  firstYear?: number | null;
  lastYear?: number | null;
}

import { ApiError, type ApiLibraryEpisodeDto, type ApiLibraryFileDto, type ApiLibraryItemDto, type ApiLibraryVideoDto, type ApiWatchStateDto } from '@tfm/api-client';
import { describe, expect, it } from 'vitest';
import {
  activeFilterCount,
  ageOf,
  continueEntries,
  decades,
  episodeCode,
  episodeFile,
  episodesAfter,
  formatClock,
  folderChoices,
  formatRuntime,
  genreRows,
  imageAtSize,
  imageSrcSet,
  isLibraryDisabled,
  itemsFilters,
  minutesLeft,
  parseBrowseFilters,
  pickFeatured,
  pickTrailers,
  progressPercent,
  resumeSeconds,
  scanPercent,
  seriesFolderOf,
  versionLabel
} from './libraryModel';

function watch(extra: Partial<ApiWatchStateDto> = {}): ApiWatchStateDto {
  return {
    channelId: 1,
    fileId: 'f',
    fileName: null,
    itemId: null,
    season: null,
    episode: null,
    positionMs: 0,
    durationMs: 0,
    progress: 0,
    completed: false,
    playCount: 0,
    firstPlayedAt: '',
    lastPlayedAt: '',
    ...extra
  };
}

function item(id: string, extra: Partial<ApiLibraryItemDto> = {}): ApiLibraryItemDto {
  return {
    id,
    kind: 'movie',
    title: id,
    originalTitle: null,
    year: 2000,
    overview: null,
    genres: [],
    rating: null,
    voteCount: null,
    runtime: null,
    posterUrl: null,
    backdropUrl: null,
    provider: 'tmdb',
    providerId: id,
    imdbId: null,
    externalIds: {},
    locked: false,
    fileCount: 1,
    channelIds: [1],
    seasonCount: 0,
    addedAt: '',
    watch: { completed: false, inProgress: false, positionMs: 0, durationMs: 0, progress: 0, episodesTotal: 0, episodesWatched: 0, lastPlayedAt: null },
    ...extra
  };
}

function file(fileId: string, extra: Partial<ApiLibraryFileDto> = {}): ApiLibraryFileDto {
  return {
    channelId: 1,
    fileId,
    fileName: `${fileId}.mkv`,
    folderPath: '/',
    size: 1,
    sizeText: '1 GB',
    status: 'matched',
    confidence: 1,
    matchSource: 'auto',
    locked: false,
    parsed: { title: `parsed ${fileId}`, year: null, season: null, episode: null, isSeries: false, source: '' },
    itemId: null,
    kind: null,
    season: null,
    episode: null,
    file: {} as ApiLibraryFileDto['file'],
    watch: null,
    item: null,
    scannedAt: '',
    error: null,
    ...extra
  };
}

describe('progress helpers', () => {
  it('computes the percentage from progress, or from the position', () => {
    expect(progressPercent(watch({ progress: 0.4464 }))).toBe(44.6);
    expect(progressPercent(watch({ positionMs: 30, durationMs: 120 }))).toBe(25);
    expect(progressPercent(watch({ progress: 1.7 }))).toBe(100);
    expect(progressPercent(null)).toBe(0);
  });

  it('resumes from the position unless finished or barely started', () => {
    expect(resumeSeconds(watch({ positionMs: 125_400 }))).toBe(125);
    expect(resumeSeconds(watch({ positionMs: 5_000 }))).toBe(0);
    expect(resumeSeconds(watch({ positionMs: 125_400, completed: true }))).toBe(0);
  });

  it('formats runtimes, clocks and minutes left', () => {
    expect(formatRuntime(132)).toBe('2 h 12 min');
    expect(formatRuntime(45)).toBe('45 min');
    expect(formatRuntime(120)).toBe('2 h');
    expect(formatRuntime(null)).toBe('');
    expect(formatClock(3_725_000)).toBe('1:02:05');
    expect(formatClock(65_000)).toBe('1:05');
    expect(minutesLeft(watch({ positionMs: 60_000, durationMs: 150_000 }))).toBe(2);
  });

  it('builds episode codes', () => {
    expect(episodeCode(1, 2)).toBe('S01E02');
    expect(episodeCode(10, null)).toBe('S10');
    expect(episodeCode(null, null)).toBe('');
  });
});

describe('continueEntries', () => {
  it('keeps the most recent file per item and drops finished ones', () => {
    const series = item('bb', { kind: 'series', title: 'Breaking Bad', backdropUrl: 'http://h/b?size=w1280' });
    const files = [
      file('done', { watch: watch({ completed: true }), item: item('x') }),
      file('e5', { item: series, season: 2, episode: 5, watch: watch({ progress: 0.5 }) }),
      file('e4', { item: series, season: 2, episode: 4, watch: watch({ progress: 0.1 }) }),
      file('loose', { watch: watch({ progress: 0.3 }) })
    ];
    const entries = continueEntries(files);
    expect(entries.map((e) => e.key)).toEqual(['bb', '1:loose']);
    expect(entries[0]).toMatchObject({ title: 'Breaking Bad', subtitle: 'S02E05', percent: 50, imageUrl: 'http://h/b?size=w1280', itemId: 'bb' });
    expect(entries[1]).toMatchObject({ title: 'parsed loose', itemId: null });
  });
});

describe('home helpers', () => {
  it('features an item in progress with a backdrop first', () => {
    const a = item('a', { backdropUrl: 'x', rating: 9 });
    const b = item('b', { backdropUrl: 'y', watch: { ...item('b').watch, inProgress: true } });
    expect(pickFeatured([a, b])?.id).toBe('b');
    expect(pickFeatured([item('c'), a])?.id).toBe('a');
    expect(pickFeatured([item('c')])?.id).toBe('c');
    expect(pickFeatured([])).toBeNull();
  });

  it('rotates daily among the best rated backdrops', () => {
    const list = [item('a', { backdropUrl: 'x', rating: 9 }), item('b', { backdropUrl: 'y', rating: 8 })];
    const day0 = pickFeatured(list, new Date(0))?.id;
    const day1 = pickFeatured(list, new Date(86_400_000))?.id;
    expect(new Set([day0, day1])).toEqual(new Set(['a', 'b']));
  });

  it('picks the most populated genres', () => {
    const rows = genreRows(
      [
        { name: 'Drama', count: 10 },
        { name: 'Action', count: 10 },
        { name: 'Western', count: 1 },
        { name: 'Comedy', count: 5 }
      ],
      2
    );
    expect(rows.map((g) => g.name)).toEqual(['Action', 'Drama']);
  });
});

describe('misc helpers', () => {
  it('replaces the size of an image URL', () => {
    expect(imageAtSize('http://h/api/v1/library/images/abc?size=w342', 'w92')).toBe('http://h/api/v1/library/images/abc?size=w92');
    expect(imageAtSize('/img/k', 'w500')).toBe('/img/k?size=w500');
    expect(imageAtSize(null, 'w92')).toBeNull();
  });

  it('builds a 1x/2x srcset for a library image', () => {
    expect(imageSrcSet('/api/v1/library/images/abc?size=w300', 'w300', 'w780')).toBe(
      '/api/v1/library/images/abc?size=w300 1x, /api/v1/library/images/abc?size=w780 2x'
    );
    expect(imageSrcSet(undefined, 'w300', 'w780')).toBeUndefined();
  });

  it('describes a version from its file name', () => {
    expect(versionLabel({ fileName: 'Dune.2021.1080p.BluRay.x265.Castellano.mkv', sizeText: '4.2 GB' })).toBe('1080p · BluRay · x265 · Castellano · 4.2 GB');
    expect(versionLabel({ fileName: 'movie.mp4', sizeText: '1 GB' })).toBe('1 GB');
  });

  it('picks the episode file in progress', () => {
    const ep = { files: [file('a'), file('b', { watch: watch({ positionMs: 1000 }) })] } as ApiLibraryEpisodeDto;
    expect(episodeFile(ep)?.fileId).toBe('b');
    expect(episodeFile({ files: [] } as unknown as ApiLibraryEpisodeDto)).toBeNull();
  });

  it('computes the scan percentage', () => {
    expect(scanPercent({ running: true, channelsTotal: 4, channelsScanned: 1 } as never)).toBe(25);
    expect(scanPercent({ running: true, channelsTotal: 0, channelsScanned: 0 } as never)).toBe(0);
    expect(scanPercent({ running: true, channelsTotal: 4, channelsScanned: 3, filesToProcess: 200, filesProcessed: 20 } as never)).toBe(10);
    expect(scanPercent({ running: true, channelsTotal: 4, channelsScanned: 3, filesToProcess: 0, filesProcessed: 0 } as never)).toBe(0);
    expect(scanPercent(null)).toBe(100);
  });

  it('recognises the disabled library error', () => {
    expect(isLibraryDisabled(new ApiError('library_disabled', 'off', 503))).toBe(true);
    expect(isLibraryDisabled(new ApiError('not_found', 'x', 404))).toBe(false);
    expect(isLibraryDisabled(new Error('x'))).toBe(false);
  });

  it('parses the browse filters with sensible sort directions', () => {
    expect(parseBrowseFilters(new URLSearchParams(''), 'movie')).toMatchObject({ sortBy: 'added', desc: true, genre: null, decade: null });
    expect(parseBrowseFilters(new URLSearchParams('sort=title'), 'movie')).toMatchObject({ sortBy: 'title', desc: false });
    expect(parseBrowseFilters(new URLSearchParams('sort=title&dir=desc&decade=1990&genre=Drama'), 'all')).toMatchObject({
      desc: true,
      decade: 1990,
      genre: 'Drama'
    });
    expect(parseBrowseFilters(new URLSearchParams('decade=1995&sort=bogus'), 'all')).toMatchObject({ decade: null, sortBy: 'added' });
  });

  it('sends the decade, rating, runtime and watch filters to the server', () => {
    const filters = parseBrowseFilters(new URLSearchParams('decade=1990&rating=7&runtime=90&watch=unwatched'), 'movie');
    expect(itemsFilters(filters)).toEqual({ minYear: 1990, maxYear: 1999, minRating: 7, maxRuntime: 90, watch: 'unwatched' });
    expect(activeFilterCount(filters)).toBe(4);
    const none = parseBrowseFilters(new URLSearchParams('rating=3&runtime=45&watch=bogus'), 'movie');
    expect(itemsFilters(none)).toEqual({ minYear: undefined, maxYear: undefined, minRating: undefined, maxRuntime: undefined, watch: undefined });
    expect(activeFilterCount(none)).toBe(0);
    expect(decades(new Date(2026, 0, 1), 2000)).toEqual([2020, 2010, 2000]);
  });

  it('computes ages, at death or today', () => {
    expect(ageOf('1964-09-02', null, new Date('2026-09-01T00:00:00Z'))).toBe(61);
    expect(ageOf('1964-09-02', null, new Date('2026-09-02T00:00:00Z'))).toBe(62);
    expect(ageOf('1928-04-04', '2010-03-14')).toBe(81);
    expect(ageOf(null, null)).toBeNull();
  });
});

describe('trailers', () => {
  const video = (key: string, language: string | null, extra: Partial<ApiLibraryVideoDto> = {}): ApiLibraryVideoDto => ({
    key,
    site: 'YouTube',
    name: null,
    type: 'Trailer',
    language,
    country: null,
    official: true,
    publishedAt: null,
    watchUrl: '',
    embedUrl: '',
    ...extra
  });

  it('picks the app language, then Spanish, then English', () => {
    const videos = [video('en', 'en'), video('es', 'es'), video('fr', 'fr')];
    expect(pickTrailers(videos, 'es').map((v) => v.key)).toEqual(['es']);
    expect(pickTrailers(videos, 'gl').map((v) => v.key)).toEqual(['es']);
    expect(pickTrailers([video('gl', 'gl'), ...videos], 'gl').map((v) => v.key)).toEqual(['gl']);
    expect(pickTrailers([video('en', 'en'), video('fr', 'fr')], 'gl').map((v) => v.key)).toEqual(['en']);
    expect(pickTrailers([video('fr', 'fr')], 'es').map((v) => v.key)).toEqual(['fr']);
    expect(pickTrailers(undefined, 'es')).toEqual([]);
  });

  it('puts official trailers first, then teasers, newest first', () => {
    const videos = [
      video('teaser', 'es', { type: 'Teaser' }),
      video('old', 'es', { publishedAt: '2020-01-01' }),
      video('fan', 'es', { official: false }),
      video('new', 'es', { publishedAt: '2021-01-01' }),
      video('clip', 'es', { type: 'Clip' })
    ];
    expect(pickTrailers(videos, 'es').map((v) => v.key)).toEqual(['new', 'old', 'teaser', 'fan']);
  });
});

describe('episodesAfter', () => {
  const ep = (season: number, number: number, ...files: ApiLibraryFileDto[]): ApiLibraryEpisodeDto => ({
    season,
    number,
    title: null,
    overview: null,
    stillUrl: null,
    airDate: null,
    runtime: null,
    rating: null,
    files,
    watch: null,
    completed: false
  });
  const season = (number: number, episodes: ApiLibraryEpisodeDto[]) => ({ number, name: null, overview: null, posterUrl: null, episodeCount: null, episodes, episodesWatched: 0 });

  it('queues the episodes after the one played, specials last', () => {
    const item = {
      seasons: [
        season(0, [ep(0, 1, file('s0e1'))]),
        season(1, [ep(1, 1, file('s1e1')), ep(1, 2, file('s1e2a'), file('s1e2b'))]),
        season(2, [ep(2, 1, file('s2e1')), ep(2, 2)])
      ]
    };
    expect(episodesAfter(item, file('s1e1')).map((f) => f.fileId)).toEqual(['s1e2a', 's2e1', 's0e1']);
    expect(episodesAfter(item, file('s1e2b')).map((f) => f.fileId)).toEqual(['s2e1', 's0e1']);
    expect(episodesAfter(item, file('unknown'))).toEqual([]);
  });
});

describe('series folders', () => {
  it('lists the folder and its parents', () => {
    expect(folderChoices('/Series/Dark/Temporada 1/')).toEqual(['/Series/Dark/Temporada 1/', '/Series/Dark/', '/Series/', '/']);
    expect(folderChoices('/')).toEqual(['/']);
  });

  it('skips the season folder', () => {
    for (const season of ['Temporada 2', 'Season 02', 'S2', 'T02', '2', '2ª Temporada', 'Especiales']) {
      expect(seriesFolderOf(`/Series/Dark/${season}/`)).toBe('/Series/Dark/');
    }
    expect(seriesFolderOf('/Series/Dark/')).toBe('/Series/Dark/');
    expect(seriesFolderOf('/Temporada 2/')).toBe('/Temporada 2/');
    expect(seriesFolderOf('/')).toBe('/');
  });
});

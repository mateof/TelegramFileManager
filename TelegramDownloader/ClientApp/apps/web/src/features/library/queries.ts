import type { ApiLibraryScanStateDto, LibraryFileStatus, LibraryItemsQuery, LibraryKind, LibrarySection } from '@tfm/api-client';
import { isApiError } from '@tfm/api-client';
import { keepPreviousData, useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { toast } from '@tfm/ui';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { followScan } from './followScan';
import { useEventsMessage } from '@/lib/realtime';

/** Private query keys of the library feature. */
export const libraryKeys = {
  all: ['library'] as const,
  stats: ['library', 'stats'] as const,
  scan: ['library', 'scan'] as const,
  continue: ['library', 'continue'] as const,
  recent: (kind?: LibrarySection) => ['library', 'recent', kind ?? 'all'] as const,
  genres: (kind?: LibrarySection) => ['library', 'genres', kind ?? 'all'] as const,
  items: (query: LibraryItemsQuery) => ['library', 'items', query] as const,
  item: (id: string) => ['library', 'item', id] as const,
  person: (id: string) => ['library', 'person', id] as const,
  collection: (id: string) => ['library', 'collection', id] as const,
  upNext: ['library', 'up-next'] as const,
  files: (status: string, search: string, filters: ReviewFilters = {}) => ['library', 'files', status, search, filters] as const,
  facets: (status: string, search: string, filters: ReviewFilters = {}) => ['library', 'facets', status, search, filters] as const,
  file: (channelId: string, fileId: string) => ['library', 'file', channelId, fileId] as const,
  folder: (channelId: number | string, path: string) => ['library', 'folder', String(channelId), path] as const,
  candidates: (q: string, kind: string, year: string) => ['library', 'candidates', q, kind, year] as const
};

export const ITEMS_PAGE_SIZE = 60;

export function useLibraryStats() {
  return useQuery({ queryKey: libraryKeys.stats, queryFn: ({ signal }) => api.library.stats(signal), staleTime: 60_000 });
}

export function useContinueWatching() {
  return useQuery({ queryKey: libraryKeys.continue, queryFn: ({ signal }) => api.library.continue({ limit: 30 }, signal) });
}

export function useRecent(kind?: LibrarySection, enabled = true) {
  return useQuery({
    queryKey: libraryKeys.recent(kind),
    queryFn: ({ signal }) => api.library.recent({ kind, limit: 30 }, signal),
    enabled
  });
}

export function useGenres(kind?: LibrarySection, enabled = true) {
  return useQuery({
    queryKey: libraryKeys.genres(kind),
    queryFn: ({ signal }) => api.library.genres(kind, signal),
    staleTime: 5 * 60_000,
    enabled
  });
}

/** A single page of items (home rows). */
export function useItemsRow(query: LibraryItemsQuery, enabled = true) {
  return useQuery({
    queryKey: libraryKeys.items({ ...query, page: 1 }),
    queryFn: ({ signal }) => api.library.items({ pageSize: 24, ...query, page: 1 }, signal),
    enabled,
    staleTime: 2 * 60_000
  });
}

/** Every page of items (browse grid, infinite scroll). */
export function useItemsInfinite(query: Omit<LibraryItemsQuery, 'page'>) {
  return useInfiniteQuery({
    queryKey: [...libraryKeys.items(query), 'infinite'],
    queryFn: ({ pageParam, signal }) => api.library.items({ pageSize: ITEMS_PAGE_SIZE, ...query, page: pageParam }, signal),
    initialPageParam: 1,
    getNextPageParam: (last) => (last.page.hasNext ? last.page.page + 1 : undefined)
  });
}

export function useItem(id: string) {
  return useQuery({ queryKey: libraryKeys.item(id), queryFn: ({ signal }) => api.library.item(id, signal), enabled: !!id });
}

export function usePerson(id: string) {
  return useQuery({ queryKey: libraryKeys.person(id), queryFn: ({ signal }) => api.library.person(id, signal), enabled: !!id, staleTime: 5 * 60_000 });
}

export function useCollection(id: string) {
  return useQuery({ queryKey: libraryKeys.collection(id), queryFn: ({ signal }) => api.library.collection(id, signal), enabled: !!id, staleTime: 5 * 60_000 });
}

/** The next episode of each series being followed. Empty on servers without it. */
export function useUpNext(enabled = true) {
  return useQuery({
    queryKey: libraryKeys.upNext,
    queryFn: async ({ signal }) => {
      try {
        return await api.library.upNext({ limit: 30 }, signal);
      } catch (error) {
        if (isApiError(error) && error.status === 404) return [];
        throw error;
      }
    },
    enabled
  });
}

/** Filters of the review queue (`library.fileFilters`): `rule` goes with its `channelId`. */
export interface ReviewFilters {
  kind?: LibraryKind;
  channelId?: number;
  rule?: string;
}

export function useReviewFiles(status: LibraryFileStatus, search: string, filters: ReviewFilters = {}) {
  return useInfiniteQuery({
    queryKey: libraryKeys.files(status, search, filters),
    queryFn: ({ pageParam, signal }) =>
      api.library.files({ status, search: search || undefined, ...filters, page: pageParam, pageSize: 50 }, signal),
    initialPageParam: 1,
    getNextPageParam: (last) => (last.page.hasNext ? last.page.page + 1 : undefined)
  });
}

/**
 * How many files of the status (and search) each kind, channel and folder rule keeps, each
 * with the other filters. Null on servers without it. The previous counts stay while the
 * next ones load, so the filters do not blink.
 */
export function useReviewFacets(status: LibraryFileStatus, search: string, filters: ReviewFilters = {}) {
  return useQuery({
    queryKey: libraryKeys.facets(status, search, filters),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => {
      try {
        return await api.library.fileFacets({ status, search: search || undefined, ...filters }, signal);
      } catch (error) {
        if (isApiError(error) && error.status === 404) return null;
        throw error;
      }
    },
    staleTime: 30_000
  });
}

/**
 * State of the library scan: the REST state, kept fresh by the `LibraryScan`
 * event of /hubs/events. When a scan ends the catalogue is refetched.
 */
export function useScanState(enabled = true) {
  const qc = useQueryClient();
  const query = useQuery({ queryKey: libraryKeys.scan, queryFn: ({ signal }) => api.library.scanState(signal), staleTime: 30_000, enabled });
  useEventsMessage('LibraryScan', (e) => {
    const previous = qc.getQueryData<ApiLibraryScanStateDto | null>(libraryKeys.scan);
    const next: ApiLibraryScanStateDto | null = e.progress ?? (previous ? { ...previous, running: e.running } : null);
    qc.setQueryData(libraryKeys.scan, next);
    if (previous?.running && !e.running) void qc.invalidateQueries({ queryKey: libraryKeys.all, predicate: (q) => q.queryKey[1] !== 'scan' });
  });
  return query;
}

export function useScanActions() {
  const qc = useQueryClient();
  const start = useMutation({
    mutationFn: (force: boolean) => api.library.scan({ force }),
    onSuccess: () => {
      toast.success(t('Library scan started'));
      void qc.invalidateQueries({ queryKey: libraryKeys.scan });
    },
    onError: (error) => toast.error(t('Could not start the scan'), { description: errorMessage(error) })
  });
  const cancel = useMutation({
    mutationFn: () => api.library.cancelScan(),
    onSuccess: () => void qc.invalidateQueries({ queryKey: libraryKeys.scan }),
    onError: (error) => toast.error(t('Could not cancel the scan'), { description: errorMessage(error) })
  });
  return { start, cancel };
}

/** Refetches the library when the scan started by a change of a folder ends: a short one sends no event. */
export function useFollowScan() {
  const qc = useQueryClient();
  const invalidate = useInvalidateLibrary();
  return () =>
    void followScan(async () => {
      const state = await api.library.scanState();
      qc.setQueryData(libraryKeys.scan, state);
      return state?.running ?? false;
    }, () => void invalidate());
}

/** Invalidates everything the library shows (after a watched mark, a match...). */
export function useInvalidateLibrary() {
  const qc = useQueryClient();
  return () => qc.invalidateQueries({ queryKey: libraryKeys.all, predicate: (q) => q.queryKey[1] !== 'scan' && q.queryKey[1] !== 'candidates' });
}

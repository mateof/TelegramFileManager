import type { ApiLibraryListDto, LibraryListFilter, LibrarySection } from '@tfm/api-client';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { toast } from '@tfm/ui';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import type { BrowseFilters } from './libraryModel';

/** Id of "Mi lista" for the server, whoever the user is. */
export const WATCHLIST = 'watchlist';

export const listKeys = {
  all: ['library', 'lists'] as const,
  one: (id: string) => ['library', 'lists', id] as const
};

/** The lists of the user, "Mi lista" first. */
export function useLists(enabled = true) {
  return useQuery({ queryKey: listKeys.all, queryFn: ({ signal }) => api.library.lists(signal), enabled, staleTime: 60_000 });
}

/** One list with its titles. */
export function useList(id: string, enabled = true) {
  return useQuery({ queryKey: listKeys.one(id), queryFn: ({ signal }) => api.library.list(id, signal), enabled: enabled && !!id, staleTime: 60_000 });
}

/** The name of a list as the user reads it ("Mi lista" is translated). */
export function listName(list: Pick<ApiLibraryListDto, 'name' | 'isWatchlist'>): string {
  return list.isWatchlist ? t('My list') : list.name;
}

/** Adds and removes titles; the library is refetched (detail flags, rows, lists). */
export function useListActions() {
  const qc = useQueryClient();
  const refresh = () => void qc.invalidateQueries({ queryKey: ['library'] });
  const onError = (error: unknown) => toast.error(t('Could not change the list'), { description: errorMessage(error) });
  const add = useMutation({
    mutationFn: ({ listId, itemId }: { listId: string; itemId: string }) => api.library.addToList(listId, itemId),
    onSuccess: refresh,
    onError
  });
  const remove = useMutation({
    mutationFn: ({ listId, itemId }: { listId: string; itemId: string }) => api.library.removeFromList(listId, itemId),
    onSuccess: refresh,
    onError
  });
  return { add, remove, refresh };
}

/** The filters of the browse page as a smart list keeps them. */
export function listFilterOf(f: BrowseFilters): LibraryListFilter {
  return {
    kind: f.kind === 'all' ? null : f.kind,
    genre: f.genre,
    search: f.search || null,
    minYear: f.decade,
    maxYear: f.decade != null ? f.decade + 9 : null,
    minRating: f.minRating,
    maxRuntime: f.maxRuntime,
    watch: f.watch,
    ...(f.duplicates ? { duplicates: true } : {}),
    sortBy: f.sortBy,
    sortDescending: f.desc
  };
}

/** The browse page with the filter of a smart list, to change it (`list` says where to save it). */
export function browseLinkOf(filter: LibraryListFilter | null | undefined, listId: string): string {
  const f = filter ?? {};
  const section = f.kind === 'movie' ? 'movies' : f.kind === 'series' ? 'series' : f.kind === 'documentary' ? 'documentaries' : 'all';
  const p = new URLSearchParams();
  if (f.genre) p.set('genre', f.genre);
  if (f.search) p.set('q', f.search);
  if (f.minYear != null && f.minYear % 10 === 0) p.set('decade', String(f.minYear));
  if (f.minRating != null) p.set('rating', String(f.minRating));
  if (f.maxRuntime != null) p.set('runtime', String(f.maxRuntime));
  if (f.watch) p.set('watch', f.watch);
  if (f.duplicates) p.set('duplicates', '1');
  if (f.sortBy) p.set('sort', f.sortBy);
  p.set('dir', f.sortDescending ? 'desc' : 'asc');
  p.set('list', listId);
  return `/library/${section}?${p.toString()}`;
}

/** One line that says what a smart list keeps. */
export function filterSummary(f: LibraryListFilter | null | undefined, kindLabel: (k: LibrarySection) => string): string {
  if (!f) return t('Every title');
  const parts: string[] = [];
  if (f.kind) parts.push(kindLabel(f.kind));
  if (f.genre) parts.push(f.genre);
  if (f.minYear != null && f.maxYear != null) parts.push(`${f.minYear}–${f.maxYear}`);
  if (f.minRating != null) parts.push(t('rating {value}+', { value: f.minRating }));
  if (f.maxRuntime != null) parts.push(t('up to {minutes} min', { minutes: f.maxRuntime }));
  if (f.watch === 'unwatched') parts.push(t('not watched'));
  else if (f.watch === 'inProgress') parts.push(t('in progress'));
  else if (f.watch === 'watched') parts.push(t('watched'));
  if (f.duplicates) parts.push(t('with repeated files'));
  if (f.search) parts.push(`“${f.search}”`);
  return parts.length ? parts.join(' · ') : t('Every title');
}

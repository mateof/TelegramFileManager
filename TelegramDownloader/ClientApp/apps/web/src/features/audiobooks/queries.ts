import type { AudiobooksQuery } from '@tfm/api-client';
import { keepPreviousData, useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { toast } from '@tfm/ui';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';

/** Query keys of the audiobooks feature (the player invalidates `['audiobooks']` after saving progress). */
export const audiobookKeys = {
  all: ['audiobooks'] as const,
  list: (query: AudiobooksQuery) => ['audiobooks', 'list', query] as const,
  continue: ['audiobooks', 'continue'] as const,
  recent: ['audiobooks', 'recent'] as const,
  authors: ['audiobooks', 'authors'] as const,
  series: ['audiobooks', 'series'] as const,
  book: (id: string) => ['audiobooks', 'book', id] as const,
  scan: ['audiobooks', 'scan'] as const,
  search: (bookId: string, q: string, author: string) => ['audiobooks', 'search', bookId, q, author] as const
};

export const PAGE_SIZE = 60;

export function useContinueListening(enabled = true) {
  return useQuery({ queryKey: audiobookKeys.continue, queryFn: ({ signal }) => api.audiobooks.continue(20, signal), enabled });
}

export function useRecentBooks() {
  return useQuery({ queryKey: audiobookKeys.recent, queryFn: ({ signal }) => api.audiobooks.recent(30, signal) });
}

export function useBooks(query: AudiobooksQuery, enabled = true) {
  return useInfiniteQuery({
    queryKey: audiobookKeys.list(query),
    queryFn: ({ pageParam, signal }) => api.audiobooks.list({ ...query, page: pageParam, pageSize: PAGE_SIZE }, signal),
    initialPageParam: 1,
    getNextPageParam: (last) => (last.page.hasNext ? last.page.page + 1 : undefined),
    placeholderData: keepPreviousData,
    enabled
  });
}

export function useAuthors(enabled = true) {
  return useQuery({ queryKey: audiobookKeys.authors, queryFn: ({ signal }) => api.audiobooks.authors(signal), enabled, staleTime: 60_000 });
}

export function useSeries(enabled = true) {
  return useQuery({ queryKey: audiobookKeys.series, queryFn: ({ signal }) => api.audiobooks.series(signal), enabled, staleTime: 60_000 });
}

export function useBook(id: string) {
  return useQuery({ queryKey: audiobookKeys.book(id), queryFn: ({ signal }) => api.audiobooks.get(id, signal) });
}

export function useScanState() {
  return useQuery({
    queryKey: audiobookKeys.scan,
    queryFn: ({ signal }) => api.audiobooks.scanState(signal),
    refetchInterval: (q) => (q.state.data?.running ? 2000 : false)
  });
}

/** A change to a book (identify, ignore, progress...) that refreshes everything shown of the books. */
export function useBookAction<T>(fn: (arg: T) => Promise<unknown>, success?: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: fn,
    onSuccess: () => {
      if (success) toast.success(success);
      void qc.invalidateQueries({ queryKey: audiobookKeys.all });
    },
    onError: (error) => toast.error(t('The change could not be saved'), { description: errorMessage(error) })
  });
}

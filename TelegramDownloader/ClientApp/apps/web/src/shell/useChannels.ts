import type { ApiChannelDto } from '@tfm/api-client';
import { isCancelledError, queryOptions, useIsFetching, useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query';
import { toast } from '@tfm/ui';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { queryKeys } from '@/lib/queryKeys';

const PAGE_SIZE = 500;

const channelsQuery = queryOptions({
  queryKey: queryKeys.channels,
  queryFn: async ({ signal }) => {
    const all: ApiChannelDto[] = [];
    for (let page = 1; ; page++) {
      const res = await api.channels.list({ page, pageSize: PAGE_SIZE, sortBy: 'name' }, signal);
      all.push(...res.items);
      if (!res.page.hasNext || res.items.length === 0) break;
    }
    return all;
  },
  staleTime: 5 * 60_000
});

/** Every channel visible to the account (all pages of `GET /api/v1/channels`). */
export function useChannels() {
  return useQuery(channelsQuery);
}

/** Telegram folders with their channels. Only fetched when `enabled`. */
export function useChannelFolders(enabled: boolean) {
  const channelsSettled = useQuery({ ...channelsQuery, enabled: false }).isFetched;
  return useQuery({
    queryKey: queryKeys.channelFolders,
    queryFn: ({ signal }) => api.channels.folders(signal),
    enabled: enabled && channelsSettled,
    staleTime: 5 * 60_000
  });
}

const refreshesInFlight = new WeakMap<QueryClient, Promise<void>>();

export interface RefreshChannelsOptions {
  restart?: boolean;
}

export function refreshChannels(qc: QueryClient, { restart = false }: RefreshChannelsOptions = {}): Promise<void> {
  const inFlight = refreshesInFlight.get(qc);
  if (inFlight && !restart) return inFlight;
  if (restart) void qc.cancelQueries({ queryKey: queryKeys.channels, exact: true }, { silent: true });
  const refresh: Promise<void> = qc
    .refetchQueries({ queryKey: queryKeys.channels, exact: true }, { cancelRefetch: false, throwOnError: true })
    .then(() => {
      const current = refreshesInFlight.get(qc);
      return current === refresh ? qc.invalidateQueries({ queryKey: queryKeys.channelFolders, exact: true }, { throwOnError: true }) : current;
    })
    .finally(() => {
      if (refreshesInFlight.get(qc) === refresh) refreshesInFlight.delete(qc);
    });
  refreshesInFlight.set(qc, refresh);
  return refresh;
}

const requestedByUser = new WeakSet<Promise<void>>();

function refreshChannelsForUser(qc: QueryClient, options?: RefreshChannelsOptions): Promise<void> {
  const refresh = refreshChannels(qc, options);
  requestedByUser.add(refresh);
  return refresh.catch((error: unknown) => {
    if (!isCancelledError(error)) toast.error(t('Could not refresh the channel list'), { description: errorMessage(error) });
  });
}

function isUserRefreshInFlight(qc: QueryClient): boolean {
  const inFlight = refreshesInFlight.get(qc);
  return !!inFlight && requestedByUser.has(inFlight);
}

export function useRefreshChannels() {
  const qc = useQueryClient();
  const channelsFetching = useIsFetching({ queryKey: queryKeys.channels, exact: true });
  const foldersFetching = useIsFetching({ queryKey: queryKeys.channelFolders, exact: true });
  const refresh = (options?: RefreshChannelsOptions) => refreshChannelsForUser(qc, options);
  return { refresh, refreshing: channelsFetching + foldersFetching > 0 };
}

const favouriteMutationKey = ['channels', 'favourite'] as const;
const interruptedByFavourite = new WeakMap<QueryClient, { byUser: boolean }>();

function setFavouriteInList(qc: QueryClient, id: number, isFavorite: boolean) {
  qc.setQueryData<ApiChannelDto[]>(
    queryKeys.channels,
    (list) => list?.map((c) => (c.id === id ? { ...c, isFavorite } : c)),
    { updatedAt: qc.getQueryState(queryKeys.channels)?.dataUpdatedAt }
  );
}

/** Optimistic favourite toggle. */
export function useToggleFavourite() {
  const qc = useQueryClient();
  return useMutation({
    mutationKey: favouriteMutationKey,
    mutationFn: ({ id, favourite }: { id: number; favourite: boolean }) =>
      favourite ? api.channels.addFavorite(id) : api.channels.removeFavorite(id),
    onMutate: async ({ id, favourite }) => {
      if (qc.isFetching({ queryKey: queryKeys.channels, exact: true })) {
        interruptedByFavourite.set(qc, { byUser: isUserRefreshInFlight(qc) || !!interruptedByFavourite.get(qc)?.byUser });
      }
      await qc.cancelQueries({ queryKey: queryKeys.channels });
      setFavouriteInList(qc, id, favourite);
    },
    onError: (error, { id, favourite }) => {
      setFavouriteInList(qc, id, !favourite);
      toast.error(t('Could not update the favourites'), { description: errorMessage(error) });
    },
    onSettled: () => {
      const reloadFolders = () => void qc.invalidateQueries({ queryKey: queryKeys.channelFolders });
      const interrupted = interruptedByFavourite.get(qc);
      const isLastFavourite = qc.isMutating({ mutationKey: favouriteMutationKey }) === 1;
      if (!interrupted || !isLastFavourite) {
        reloadFolders();
        return;
      }
      interruptedByFavourite.delete(qc);
      const refresh = refreshChannels(qc, { restart: true });
      if (interrupted.byUser) void refreshChannelsForUser(qc);
      refresh.catch(reloadFolders);
    }
  });
}

import { useQueryClient, type QueryClient } from '@tanstack/react-query';
import { useEffect } from 'react';
import { queryKeys } from '@/lib/queryKeys';
import { useUi } from '@/stores/ui';
import { refreshChannels } from './useChannels';

const MINUTE = 60_000;

export function isChannelRefreshDue(qc: QueryClient, minutes: number, now = Date.now()): boolean {
  const state = qc.getQueryState(queryKeys.channels);
  if (minutes <= 0 || !state || state.fetchStatus !== 'idle') return false;
  return now - Math.max(state.dataUpdatedAt, state.errorUpdatedAt) >= minutes * MINUTE;
}

export function useChannelAutoRefresh() {
  const qc = useQueryClient();
  const minutes = useUi((s) => s.channelRefreshMinutes);

  useEffect(() => {
    if (minutes === 0) return;
    const check = () => {
      if (document.visibilityState !== 'visible' || !isChannelRefreshDue(qc, minutes)) return;
      refreshChannels(qc).catch(() => undefined);
    };
    const timer = setInterval(check, MINUTE);
    document.addEventListener('visibilitychange', check);
    window.addEventListener('focus', check);
    return () => {
      clearInterval(timer);
      document.removeEventListener('visibilitychange', check);
      window.removeEventListener('focus', check);
    };
  }, [qc, minutes]);
}

import { useEffect } from 'react';
import { api } from '@/lib/api';
import { queryClient } from '@/lib/queryClient';
import { useBookSession } from '../bookStore';
import { getEngine } from '../engine';
import { currentTrack } from '../queue';
import { usePlayer } from '../store';

/** How often the position of a book being played goes to the server. */
export const BOOK_SYNC_EVERY_MS = 15_000;

/**
 * Mounted once (by the player bar): keeps the server progress of the audiobook
 * being played up to date, so every device resumes where it was left. Sends it
 * every 15 s while playing, on pause, on a track change and when the page goes
 * away (a keepalive request that outlives the page).
 */
export function useBookSync() {
  useEffect(() => {
    let lastSentAt = 0;
    let lastSent: { id: string; positionMs: number; rate: number } | null = null;

    const flush = (reason: 'tick' | 'pause' | 'leave') => {
      const book = useBookSession.getState().book;
      const state = usePlayer.getState();
      const track = currentTrack(state);
      if (!book || track?.book?.id !== book.id) return;
      const positionMs = getEngine().bookPosition();
      if (positionMs === null) return;
      const rate = state.rate || 1;
      if (reason === 'tick' && lastSent && lastSent.id === book.id && lastSent.rate === rate && Math.abs(lastSent.positionMs - positionMs) < 1000) return;
      lastSent = { id: book.id, positionMs, rate };
      lastSentAt = Date.now();
      const body = { positionMs, speed: rate };
      if (reason === 'leave') {
        // The page may be gone before an ordinary request ends
        void fetch(api.audiobooks.progressUrl(book.id), {
          method: 'PUT',
          keepalive: true,
          credentials: 'same-origin',
          headers: { 'Content-Type': 'application/json', Accept: 'application/json', 'X-Requested-With': 'tfm' },
          body: JSON.stringify(body)
        }).catch(() => undefined);
        return;
      }
      api.audiobooks
        .setProgress(book.id, body)
        .then(() => {
          if (reason === 'pause') void queryClient.invalidateQueries({ queryKey: ['audiobooks'] });
        })
        .catch(() => undefined);
    };

    const unsubscribe = usePlayer.subscribe((s, prev) => {
      if (prev.status === 'playing' && s.status === 'paused') flush('pause');
      else if (s.index !== prev.index && prev.index >= 0) flush('tick');
      else if (s.status === 'playing' && Date.now() - lastSentAt >= BOOK_SYNC_EVERY_MS) flush('tick');
    });
    const onHidden = () => {
      if (document.visibilityState === 'hidden') flush('leave');
    };
    const onPageHide = () => flush('leave');
    document.addEventListener('visibilitychange', onHidden);
    window.addEventListener('pagehide', onPageHide);
    return () => {
      unsubscribe();
      document.removeEventListener('visibilitychange', onHidden);
      window.removeEventListener('pagehide', onPageHide);
    };
  }, []);
}

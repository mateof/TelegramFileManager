import { useEffect, useMemo } from 'react';
import { chapterIndexAt, bookPosition } from '../book';
import { useBookSession } from '../bookStore';
import { hasClip } from '../clip';
import { getEngine } from '../engine';
import { useTrackMeta, type TrackMeta } from '../metadata';
import { displayTitle } from '../queue';
import { selectCurrent, usePlayer } from '../store';

/**
 * What the player shows for the current track: tags from the file win over the file name.
 * A clip (cue sheet track) keeps its own title/artist/album: the file tags describe the whole album file.
 */
export function useNowPlaying() {
  const track = usePlayer(selectCurrent);
  const book = useBookSession((s) => s.book);
  const inBook = !!track?.book && book?.id === track.book.id;
  // A book part: the chapter is the title and the book the rest (its files' tags say less)
  const chapterIndex = usePlayer((s) => (inBook && book && track?.book ? chapterIndexAt(book.chapters, bookPosition(track.book.startMs, s.position)) : -1));
  const fileMeta = useTrackMeta(inBook ? null : track);
  const clipped = hasClip(track);
  const chapterTitle = inBook && book ? (book.chapters[chapterIndex]?.title || book.title) : null;
  const meta = useMemo<TrackMeta | null>(() => {
    if (inBook && book) return { title: chapterTitle ?? book.title, artist: book.author, album: book.title, cover: book.coverUrl };
    return clipped && fileMeta ? { cover: fileMeta.cover } : fileMeta;
  }, [inBook, book, chapterTitle, clipped, fileMeta]);
  if (inBook && book) {
    return {
      track,
      title: chapterTitle ?? book.title,
      subtitle: [book.title, book.author].filter(Boolean).join(' · '),
      album: '',
      cover: book.coverUrl ?? track?.coverUrl ?? null,
      meta
    };
  }
  const cover = meta?.cover ?? track?.coverUrl ?? null;
  const title = meta?.title || (track ? displayTitle(track) : '');
  const subtitle = meta?.artist || track?.artist || track?.source || '';
  const album = meta?.album || track?.album || '';
  return { track, title, subtitle, album, cover, meta };
}

/** Keeps the lock-screen metadata in sync with the tags (mounted once, by the bar). */
export function useSyncMediaSession() {
  const { track, meta } = useNowPlaying();
  const qid = track?.qid;
  useEffect(() => {
    if (!qid) return;
    getEngine().setNowPlaying({ qid, title: meta?.title, artist: meta?.artist, album: meta?.album, cover: meta?.cover });
  }, [qid, meta]);
}

import { bookPosition, chapterIndexAt, type PlayableBook } from '../book';
import { useBookSession } from '../bookStore';
import { selectCurrent, usePlayer } from '../store';

export interface BookNow {
  book: PlayableBook;
  /** Position on the book timeline (ms). */
  positionMs: number;
  chapterIndex: number;
  chapter: PlayableBook['chapters'][number] | null;
  /** Where the current track starts on the book timeline. */
  trackStartMs: number;
}

/** The audiobook being played and where in it, or null when the current track is not a book. */
export function useBookNow(): BookNow | null {
  const track = usePlayer(selectCurrent);
  const position = usePlayer((s) => s.position);
  const book = useBookSession((s) => s.book);
  if (!track?.book || !book || book.id !== track.book.id) return null;
  const positionMs = bookPosition(track.book.startMs, position);
  const chapterIndex = chapterIndexAt(book.chapters, positionMs);
  return { book, positionMs, chapterIndex, chapter: chapterIndex >= 0 ? book.chapters[chapterIndex] : null, trackStartMs: track.book.startMs };
}

import { create } from 'zustand';
import { persist } from 'zustand/middleware';
import type { PlayableBook } from './book';

/**
 * The audiobook the queue belongs to (chapters, track starts), persisted like
 * the queue so a restored session keeps its chapters. Tracks of a book carry
 * `book.id`; when the current track has no book this is ignored.
 */
interface BookSessionState {
  book: PlayableBook | null;
  setBook: (book: PlayableBook | null) => void;
}

export const useBookSession = create<BookSessionState>()(
  persist((set) => ({ book: null, setBook: (book) => set({ book }) }), { name: 'tfm.web.player.book', version: 1 })
);

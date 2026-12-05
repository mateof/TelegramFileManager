/**
 * Audiobooks in the global player (pure: no DOM, no store). A book plays as a
 * queue of its tracks; positions are on the *book timeline* (every track one
 * after the other, in ms), which is what the server stores and what chapters
 * use. These helpers convert between that and (track, seconds in the track).
 */

export interface BookChapter {
  title: string;
  startMs: number;
  endMs: number;
}

/** The book being played: what the player needs besides the queue. */
export interface PlayableBook {
  id: string;
  title: string;
  author?: string;
  coverUrl?: string;
  durationMs: number;
  chapters: BookChapter[];
  /** Where each track starts on the book timeline. */
  trackStarts: number[];
}

/** Track and offset (ms) of a book position. Past the end: the end of the last track. */
export function locate(trackStarts: number[], positionMs: number): { index: number; offsetMs: number } {
  if (trackStarts.length === 0) return { index: 0, offsetMs: 0 };
  const p = Math.max(0, positionMs);
  let index = 0;
  for (let i = 0; i < trackStarts.length; i++) {
    if (trackStarts[i] <= p) index = i;
    else break;
  }
  // Tracks whose duration is unknown share their start: take the first of them
  while (index > 0 && trackStarts[index - 1] === trackStarts[index]) index--;
  return { index, offsetMs: p - trackStarts[index] };
}

/** Index of the chapter at a book position, -1 when there are no chapters. */
export function chapterIndexAt(chapters: BookChapter[], positionMs: number): number {
  if (chapters.length === 0) return -1;
  let found = 0;
  for (let i = 0; i < chapters.length; i++) {
    if (chapters[i].startMs <= positionMs + 1) found = i;
    else break;
  }
  return found;
}

/** Book position of a track position (seconds in the track). */
export function bookPosition(trackStartMs: number, trackSeconds: number): number {
  return Math.max(0, Math.round(trackStartMs + (Number.isFinite(trackSeconds) ? trackSeconds : 0) * 1000));
}

/** Where "previous chapter" goes: the start of this chapter, or the previous one within its first 3 s. */
export function previousChapterStart(chapters: BookChapter[], positionMs: number): number {
  const i = chapterIndexAt(chapters, positionMs);
  if (i < 0) return 0;
  if (positionMs - chapters[i].startMs > 3000 || i === 0) return chapters[i].startMs;
  return chapters[i - 1].startMs;
}

/** Start of the next chapter, or null at the last one. */
export function nextChapterStart(chapters: BookChapter[], positionMs: number): number | null {
  const i = chapterIndexAt(chapters, positionMs);
  return i >= 0 && i + 1 < chapters.length ? chapters[i + 1].startMs : null;
}

/** "2 h 05 min", "45 min", "30 s". */
export function formatLength(ms: number): string {
  const totalMinutes = Math.floor(ms / 60000);
  const hours = Math.floor(totalMinutes / 60);
  const minutes = totalMinutes % 60;
  if (hours > 0) return `${hours} h ${String(minutes).padStart(2, '0')} min`;
  if (totalMinutes > 0) return `${totalMinutes} min`;
  return `${Math.max(0, Math.round(ms / 1000))} s`;
}

/** Playback speeds offered for books. */
export const BOOK_SPEEDS = [0.75, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3];

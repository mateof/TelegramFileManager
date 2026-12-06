import { describe, expect, it } from 'vitest';
import { bookPosition, chapterIndexAt, formatLength, locate, nextChapterStart, previousChapterStart } from './book';

const chapters = [
  { title: 'Uno', startMs: 0, endMs: 60_000 },
  { title: 'Dos', startMs: 60_000, endMs: 120_000 },
  { title: 'Tres', startMs: 120_000, endMs: 200_000 }
];

describe('book timeline', () => {
  it('locates a book position in its track', () => {
    expect(locate([0, 100_000, 250_000], 120_000)).toEqual({ index: 1, offsetMs: 20_000 });
    expect(locate([0, 100_000, 250_000], 0)).toEqual({ index: 0, offsetMs: 0 });
    expect(locate([0, 100_000, 250_000], 900_000)).toEqual({ index: 2, offsetMs: 650_000 });
  });

  it('goes back to the first of several tracks with an unknown duration', () => {
    expect(locate([0, 0, 0], 5_000)).toEqual({ index: 0, offsetMs: 5_000 });
  });

  it('turns a track position into a book position', () => {
    expect(bookPosition(100_000, 12.5)).toBe(112_500);
  });

  it('finds the chapter of a position', () => {
    expect(chapterIndexAt(chapters, 59_000)).toBe(0);
    expect(chapterIndexAt(chapters, 60_000)).toBe(1);
    expect(chapterIndexAt([], 10)).toBe(-1);
  });

  it('previous goes to the start of the chapter, or to the one before in its first seconds', () => {
    expect(previousChapterStart(chapters, 90_000)).toBe(60_000);
    expect(previousChapterStart(chapters, 61_000)).toBe(0);
    expect(nextChapterStart(chapters, 61_000)).toBe(120_000);
    expect(nextChapterStart(chapters, 150_000)).toBeNull();
  });

  it('formats lengths', () => {
    expect(formatLength(2 * 3600_000 + 5 * 60_000)).toBe('2 h 05 min');
    expect(formatLength(45 * 60_000)).toBe('45 min');
  });
});

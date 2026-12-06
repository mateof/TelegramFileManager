import type { ApiAudiobookDetailDto } from '@tfm/api-client';
import { describe, expect, it } from 'vitest';
import { chapterAt, progressPercent, resumePosition, seriesLabel, toPlayable } from './model';

const progress = (o: Partial<NonNullable<ApiAudiobookDetailDto['progress']>>) => ({
  positionMs: 0,
  durationMs: 100,
  progress: 0,
  finished: false,
  finishedAt: null,
  speed: null,
  startedAt: '',
  lastPlayedAt: '',
  ...o
});

describe('audiobooks model', () => {
  it('resumes where it was left, or from the start when finished', () => {
    expect(resumePosition(progress({ positionMs: 5000 }))).toBe(5000);
    expect(resumePosition(progress({ positionMs: 5000, finished: true }))).toBe(0);
    expect(resumePosition(null)).toBe(0);
  });

  it('shows a finished book as complete', () => {
    expect(progressPercent(progress({ progress: 0.25 }))).toBe(25);
    expect(progressPercent(progress({ finished: true, progress: 0.2 }))).toBe(100);
  });

  it('labels series with their number', () => {
    expect(seriesLabel({ name: 'Mistborn', sequence: '2' })).toBe('Mistborn, book 2');
    expect(seriesLabel({ name: 'Mistborn', sequence: null })).toBe('Mistborn');
  });

  it('finds the chapter of a position', () => {
    expect(chapterAt([{ startMs: 0 }, { startMs: 100 }], 150)).toBe(1);
    expect(chapterAt([], 150)).toBe(-1);
  });

  it('turns a book into the player queue', () => {
    const { book, tracks } = toPlayable({
      id: 'b1',
      title: 'Dune',
      authors: ['Frank Herbert'],
      coverUrl: 'c.jpg',
      durationMs: 300,
      channelId: 7,
      chapters: [{ index: 0, title: 'Uno', startMs: 0, endMs: 300 }],
      tracks: [
        { index: 0, fileId: 'f1', fileName: '01.mp3', title: null, size: 1, durationMs: 100, startMs: 0, isSplit: false, messageId: 1, contentUrl: 'u1', playbackUrl: 'p1' },
        { index: 1, fileId: 'f2', fileName: '02.mp3', title: 'Dos', size: 1, durationMs: 200, startMs: 100, isSplit: false, messageId: 2, contentUrl: 'u2', playbackUrl: 'p2' }
      ]
    } as unknown as ApiAudiobookDetailDto);
    expect(book.trackStarts).toEqual([0, 100]);
    expect(tracks.map((t) => [t.url, t.title, t.book?.startMs, t.channelId])).toEqual([
      ['p1', '01.mp3', 0, '7'],
      ['p2', 'Dos', 100, '7']
    ]);
  });
});

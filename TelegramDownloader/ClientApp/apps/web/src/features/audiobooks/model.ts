import type { ApiAudiobookDetailDto, ApiAudiobookDto, ApiAudiobookProgressDto, AudiobookSeriesRef } from '@tfm/api-client';
import { ApiErrorCodes, isApiError } from '@tfm/api-client';
import type { AudioTrack, PlayableBook } from '@/features/player/public';
import { t } from '@/i18n';

/** Pure helpers of the audiobooks feature (no React, no API). */

export function isAudiobooksDisabled(error: unknown): boolean {
  return isApiError(error) && error.code === ApiErrorCodes.AudiobooksDisabled;
}

/** 0-100 of a book's progress (100 when finished). */
export function progressPercent(progress: ApiAudiobookProgressDto | null | undefined): number {
  if (!progress) return 0;
  if (progress.finished) return 100;
  return Math.max(0, Math.min(100, progress.progress * 100));
}

export function inProgress(progress: ApiAudiobookProgressDto | null | undefined): boolean {
  return !!progress && !progress.finished && progress.positionMs > 0;
}

/** "Saga, 2" / "Saga". */
export function seriesLabel(series: AudiobookSeriesRef | undefined): string | null {
  if (!series) return null;
  return series.sequence ? t('{series}, book {number}', { series: series.name, number: series.sequence }) : series.name;
}

export function authorsLabel(book: Pick<ApiAudiobookDto, 'authors'>): string {
  return book.authors.join(', ');
}

/** Where "Play" starts: the saved position, or the start when there is none or the book was finished. */
export function resumePosition(progress: ApiAudiobookProgressDto | null | undefined): number {
  if (!progress || progress.finished) return 0;
  return Math.max(0, progress.positionMs);
}

/** The book as the player takes it: chapters, track starts and the tracks of the queue. */
export function toPlayable(book: ApiAudiobookDetailDto): { book: PlayableBook; tracks: AudioTrack[] } {
  const author = authorsLabel(book) || undefined;
  const playable: PlayableBook = {
    id: book.id,
    title: book.title,
    author,
    coverUrl: book.coverUrl ?? undefined,
    durationMs: book.durationMs,
    chapters: book.chapters.map((c) => ({ title: c.title, startMs: c.startMs, endMs: c.endMs })),
    trackStarts: book.tracks.map((tr) => tr.startMs)
  };
  const tracks: AudioTrack[] = book.tracks.map((tr) => ({
    id: `${book.channelId}:${tr.fileId}`,
    title: tr.title || tr.fileName,
    artist: author,
    album: book.title,
    source: book.title,
    url: tr.playbackUrl,
    coverUrl: book.coverUrl ?? undefined,
    channelId: String(book.channelId),
    fileId: tr.fileId,
    size: tr.size,
    durationSeconds: tr.durationMs > 0 ? tr.durationMs / 1000 : undefined,
    book: { id: book.id, startMs: tr.startMs }
  }));
  return { book: playable, tracks };
}

export function statusLabel(status: string): string {
  if (status === 'matched') return t('Identified');
  if (status === 'review') return t('To review');
  if (status === 'unmatched') return t('Not identified');
  if (status === 'ignored') return t('Ignored');
  return status;
}

/** The chapter at a position of the book (index), -1 without chapters. */
export function chapterAt(chapters: { startMs: number }[], positionMs: number): number {
  let found = -1;
  for (let i = 0; i < chapters.length; i++) {
    if (chapters[i].startMs <= positionMs + 1) found = i;
    else break;
  }
  return found;
}

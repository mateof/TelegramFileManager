import type { ApiAudiobookDetailDto } from '@tfm/api-client';
import { toast } from '@tfm/ui';
import { playBook } from '@/features/player/public';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { resumePosition, toPlayable } from './model';

/** Plays a book from `positionMs`, or where it was left. */
export function playDetail(book: ApiAudiobookDetailDto, positionMs?: number): void {
  if (book.tracks.length === 0) {
    toast.error(t('This book has no audio files'));
    return;
  }
  const { book: playable, tracks } = toPlayable(book);
  playBook(playable, tracks, positionMs ?? resumePosition(book.progress), book.progress?.speed);
}

/** Loads a book and plays it where it was left (cards, "continue listening"). */
export async function playBookById(id: string): Promise<void> {
  try {
    playDetail(await api.audiobooks.get(id));
  } catch (error) {
    toast.error(t('Could not play the book'), { description: errorMessage(error) });
  }
}

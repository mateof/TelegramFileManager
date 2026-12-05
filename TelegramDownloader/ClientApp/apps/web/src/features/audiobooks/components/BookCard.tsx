import type { ApiAudiobookDto } from '@tfm/api-client';
import { cn } from '@tfm/ui';
import { Check, Play } from 'lucide-react';
import { Link } from 'react-router';
import { formatLength } from '@/features/player/public';
import { t } from '@/i18n';
import { authorsLabel, inProgress, progressPercent, seriesLabel } from '../model';
import { playBookById } from '../playback';
import { BookCover } from './BookCover';

export function BookProgress({ percent, className }: { percent: number; className?: string }) {
  if (percent <= 0) return null;
  return (
    <div className={cn('h-1 w-full overflow-hidden rounded-full bg-black/40', className)} role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.round(percent)} aria-label={t('Listened')}>
      <div className="h-full rounded-full bg-primary" style={{ width: `${percent}%` }} />
    </div>
  );
}

/** Cover card of a book: opens it; the play button resumes it. */
export function BookCard({ book, className, showProgressText }: { book: ApiAudiobookDto; className?: string; showProgressText?: boolean }) {
  const percent = progressPercent(book.progress);
  const left = book.progress && inProgress(book.progress) ? Math.max(0, book.durationMs - book.progress.positionMs) : 0;
  const series = seriesLabel(book.series[0]);
  return (
    <div className={cn('group relative flex flex-col gap-2', className)}>
      <Link to={`/audiobooks/${encodeURIComponent(book.id)}`} className="flex flex-col gap-2 rounded-xl outline-none focus-visible:ring-2 focus-visible:ring-ring" title={book.title}>
        <div className="relative overflow-hidden rounded-xl shadow-soft ring-1 ring-white/5 transition-[transform,box-shadow] duration-300 group-hover:-translate-y-1 group-hover:shadow-elevated">
          <BookCover src={book.coverUrl} title={book.title} className="w-full" />
          {book.progress?.finished && (
            <span className="absolute right-2 top-2 flex size-6 items-center justify-center rounded-full bg-primary text-on-accent shadow-soft" title={t('Finished')}>
              <Check className="size-3.5" strokeWidth={3} />
            </span>
          )}
          <div className="absolute inset-x-2 bottom-2">
            <BookProgress percent={book.progress?.finished ? 0 : percent} />
          </div>
        </div>
        <div className="min-w-0 px-0.5">
          <p className="truncate text-sm font-medium text-fg">{book.title}</p>
          <p className="truncate text-xs text-fg-subtle">{authorsLabel(book) || series || ' '}</p>
          {showProgressText && left > 0 && <p className="truncate text-xs text-fg-muted">{t('{time} left', { time: formatLength(left) })}</p>}
        </div>
      </Link>
      <button
        type="button"
        onClick={() => void playBookById(book.id)}
        aria-label={inProgress(book.progress) ? t('Continue listening to {title}', { title: book.title }) : t('Play {title}', { title: book.title })}
        className="absolute left-1/2 top-[calc(50%-1.5rem)] flex size-12 -translate-x-1/2 -translate-y-1/2 items-center justify-center rounded-full bg-fg/90 text-bg opacity-0 shadow-elevated transition-opacity focus-visible:opacity-100 group-hover:opacity-100"
      >
        <Play className="size-5 translate-x-px fill-current" />
      </button>
    </div>
  );
}

import type { ApiAudiobookBookmarkDto, ApiAudiobookDetailDto } from '@tfm/api-client';
import {
  Badge,
  Button,
  cn,
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
  EmptyState,
  IconButton,
  Input,
  Skeleton
} from '@tfm/ui';
import {
  ArrowLeft,
  BookAudio,
  Check,
  EyeOff,
  Eye,
  MoreHorizontal,
  Pencil,
  Play,
  RefreshCw,
  RotateCcw,
  Search,
  Trash2,
  TriangleAlert,
  Undo2
} from 'lucide-react';
import { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router';
import { formatLength } from '@/features/player/public';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { BookProgress } from '../components/BookCard';
import { BookCover } from '../components/BookCover';
import { IdentifyBookDialog } from '../components/IdentifyBookDialog';
import { chapterAt, inProgress, isAudiobooksDisabled, progressPercent, resumePosition, seriesLabel, statusLabel } from '../model';
import { playDetail } from '../playback';
import { useBook, useBookAction } from '../queries';

function clock(ms: number): string {
  const s = Math.max(0, Math.floor(ms / 1000));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const sec = s % 60;
  return h > 0 ? `${h}:${String(m).padStart(2, '0')}:${String(sec).padStart(2, '0')}` : `${m}:${String(sec).padStart(2, '0')}`;
}

function Bookmarks({ book }: { book: ApiAudiobookDetailDto }) {
  const [editing, setEditing] = useState<{ id: string; note: string } | null>(null);
  const save = useBookAction((b: { id: string; note: string }) => api.audiobooks.updateBookmark(book.id, b.id, b.note.trim() || null));
  const remove = useBookAction((b: ApiAudiobookBookmarkDto) => api.audiobooks.deleteBookmark(book.id, b.id), t('Bookmark deleted'));
  if (book.bookmarks.length === 0) return <p className="text-sm text-fg-muted">{t('Add bookmarks from the player while listening.')}</p>;
  return (
    <ul className="flex flex-col divide-y divide-border rounded-xl border border-border">
      {book.bookmarks.map((b) => (
        <li key={b.id} className="flex items-center gap-3 px-3 py-2">
          <IconButton size="sm" label={t('Play from here')} onClick={() => playDetail(book, b.positionMs)}>
            <Play />
          </IconButton>
          <span className="w-16 shrink-0 text-sm tabular-nums text-fg-muted">{clock(b.positionMs)}</span>
          {editing?.id === b.id ? (
            <form
              className="flex flex-1 items-center gap-2"
              onSubmit={(e) => {
                e.preventDefault();
                save.mutate(editing, { onSuccess: () => setEditing(null) });
              }}
            >
              <Input autoFocus aria-label={t('Note')} value={editing.note} maxLength={500} onChange={(e) => setEditing({ ...editing, note: e.target.value })} className="flex-1" />
              <Button size="sm" type="submit" loading={save.isPending}>
                {t('Save')}
              </Button>
            </form>
          ) : (
            <span className="min-w-0 flex-1 truncate text-sm text-fg">{b.note ?? <span className="text-fg-subtle">{chapterTitleAt(book, b.positionMs)}</span>}</span>
          )}
          <IconButton size="sm" label={t('Edit the note')} onClick={() => setEditing({ id: b.id, note: b.note ?? '' })}>
            <Pencil />
          </IconButton>
          <IconButton size="sm" label={t('Delete the bookmark')} onClick={() => remove.mutate(b)}>
            <Trash2 />
          </IconButton>
        </li>
      ))}
    </ul>
  );
}

function chapterTitleAt(book: ApiAudiobookDetailDto, positionMs: number): string {
  const i = chapterAt(book.chapters, positionMs);
  return i >= 0 ? book.chapters[i].title : '';
}

function Chapters({ book }: { book: ApiAudiobookDetailDto }) {
  const current = inProgress(book.progress) ? chapterAt(book.chapters, book.progress!.positionMs) : -1;
  if (book.chapters.length <= 1) return <p className="text-sm text-fg-muted">{t('This book has no chapters.')}</p>;
  return (
    <ol className="flex flex-col rounded-xl border border-border">
      {book.chapters.map((c, i) => (
        <li key={`${i}-${c.startMs}`}>
          <button
            type="button"
            onClick={() => playDetail(book, c.startMs)}
            className={cn('flex w-full items-center gap-3 px-3 py-2 text-left text-sm hover:bg-fg/5', i === current && 'bg-primary/10 font-semibold text-primary')}
          >
            <span className="w-7 shrink-0 text-right text-xs tabular-nums text-fg-subtle">{i + 1}</span>
            <span className="min-w-0 flex-1 truncate">{c.title}</span>
            <span className="shrink-0 text-xs tabular-nums text-fg-muted">{clock(c.endMs - c.startMs)}</span>
          </button>
        </li>
      ))}
    </ol>
  );
}

function Actions({ book, onIdentify }: { book: ApiAudiobookDetailDto; onIdentify: () => void }) {
  const finished = !!book.progress?.finished;
  const toggleFinished = useBookAction(() => (finished ? api.audiobooks.markNotFinished(book.id) : api.audiobooks.markFinished(book.id)));
  const refresh = useBookAction(() => api.audiobooks.refresh(book.id), t('Book read again'));
  const ignore = useBookAction(() => (book.status === 'ignored' ? api.audiobooks.unignore(book.id) : api.audiobooks.ignore(book.id)));
  const forget = useBookAction(() => api.audiobooks.unidentify(book.id), t('The next scan will identify it again'));
  const reset = useBookAction(() => api.audiobooks.resetProgress(book.id));
  const resume = resumePosition(book.progress);
  return (
    <div className="flex flex-wrap items-center gap-2">
      <Button size="lg" icon={<Play className="fill-current" />} onClick={() => playDetail(book)} disabled={book.tracks.length === 0}>
        {resume > 0 ? t('Continue · {time}', { time: clock(resume) }) : t('Play')}
      </Button>
      {resume > 0 && (
        <Button size="lg" variant="secondary" icon={<RotateCcw />} onClick={() => playDetail(book, 0)}>
          {t('From the start')}
        </Button>
      )}
      <Button size="lg" variant="ghost" icon={finished ? <Undo2 /> : <Check />} loading={toggleFinished.isPending} onClick={() => toggleFinished.mutate(undefined)}>
        {finished ? t('Mark as not finished') : t('Mark as finished')}
      </Button>
      <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <IconButton label={t('More options')}>
            <MoreHorizontal />
          </IconButton>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end">
          <DropdownMenuItem icon={<Search />} onSelect={onIdentify}>
            {t('Identify...')}
          </DropdownMenuItem>
          <DropdownMenuItem icon={<RefreshCw />} onSelect={() => refresh.mutate(undefined)}>
            {t('Read the files and the metadata again')}
          </DropdownMenuItem>
          {book.provider && (
            <DropdownMenuItem icon={<Undo2 />} onSelect={() => forget.mutate(undefined)}>
              {t('Forget the identification')}
            </DropdownMenuItem>
          )}
          {book.progress && (
            <DropdownMenuItem icon={<RotateCcw />} onSelect={() => reset.mutate(undefined)}>
              {t('Forget the position')}
            </DropdownMenuItem>
          )}
          <DropdownMenuSeparator />
          <DropdownMenuItem icon={book.status === 'ignored' ? <Eye /> : <EyeOff />} onSelect={() => ignore.mutate(undefined)}>
            {book.status === 'ignored' ? t('Show it again') : t('This is not an audiobook')}
          </DropdownMenuItem>
        </DropdownMenuContent>
      </DropdownMenu>
    </div>
  );
}

/** One audiobook: its details, chapters, bookmarks and files, and playing it. */
export default function AudiobookPage() {
  const { id = '' } = useParams();
  const book = useBook(id);
  const [identifying, setIdentifying] = useState(false);
  const [moreText, setMoreText] = useState(false);
  const data = book.data;

  useEffect(() => {
    if (data) document.title = `${data.title} · TFM`;
  }, [data]);

  if (book.isPending) {
    return (
      <div className="mx-auto flex w-full max-w-5xl gap-6 p-6">
        <Skeleton className="aspect-square w-64 rounded-2xl" />
        <div className="flex flex-1 flex-col gap-3">
          <Skeleton className="h-8 w-2/3" />
          <Skeleton className="h-5 w-1/3" />
          <Skeleton className="h-24" />
        </div>
      </div>
    );
  }
  if (book.isError || !data) {
    return (
      <div className="mx-auto max-w-3xl p-6">
        <EmptyState
          icon={<TriangleAlert />}
          title={isAudiobooksDisabled(book.error) ? t('Audiobooks are off') : t('Could not load the book')}
          description={errorMessage(book.error)}
          action={
            <Button asChild variant="secondary">
              <Link to="/audiobooks">{t('Back to the audiobooks')}</Link>
            </Button>
          }
        />
      </div>
    );
  }

  const percent = progressPercent(data.progress);
  const left = data.progress && inProgress(data.progress) ? data.durationMs - data.progress.positionMs : 0;
  const series = data.series[0];
  const info = [data.year, data.durationMs > 0 ? formatLength(data.durationMs) : null, data.chapters.length > 1 ? t('{count} chapters', { count: data.chapters.length }) : null, data.language?.toUpperCase(), data.publisher]
    .filter(Boolean)
    .join(' · ');

  return (
    <div className="relative">
      <div aria-hidden className="pointer-events-none absolute inset-x-0 top-0 h-80 overflow-hidden">
        {data.coverUrl && <img src={data.coverUrl} alt="" className="size-full scale-110 object-cover opacity-30 blur-3xl saturate-150" />}
        <div className="absolute inset-0 bg-gradient-to-b from-transparent to-bg" />
      </div>
      <div className="relative mx-auto flex w-full max-w-5xl flex-col gap-8 p-4 pb-12 sm:p-6">
        <Button variant="ghost" size="sm" icon={<ArrowLeft />} asChild className="self-start">
          <Link to="/audiobooks">{t('Audiobooks')}</Link>
        </Button>

        <section className="flex flex-col gap-6 sm:flex-row">
          <BookCover src={data.coverUrl} title={data.title} eager className="w-56 shrink-0 self-center rounded-2xl shadow-elevated sm:w-64 sm:self-start" />
          <div className="flex min-w-0 flex-1 flex-col gap-3">
            {(data.status === 'review' || data.status === 'unmatched' || data.status === 'ignored') && (
              <div className="flex flex-wrap items-center gap-2">
                <Badge tone={data.status === 'review' ? 'warning' : 'neutral'}>{statusLabel(data.status)}</Badge>
                {data.status !== 'ignored' && (
                  <Button size="sm" variant="secondary" icon={<Search />} onClick={() => setIdentifying(true)}>
                    {t('Identify...')}
                  </Button>
                )}
              </div>
            )}
            <div>
              <h1 className="text-3xl font-bold tracking-tight text-fg">{data.title}</h1>
              {data.subtitle && <p className="text-lg text-fg-muted">{data.subtitle}</p>}
            </div>
            {data.authors.length > 0 && (
              <p className="text-base text-fg">
                {data.authors.map((a, i) => (
                  <span key={a}>
                    {i > 0 && ', '}
                    <Link to={`/audiobooks?view=all&author=${encodeURIComponent(a)}&sort=series`} className="hover:underline">
                      {a}
                    </Link>
                  </span>
                ))}
              </p>
            )}
            {data.narrators.length > 0 && <p className="text-sm text-fg-muted">{t('Narrated by {names}', { names: data.narrators.join(', ') })}</p>}
            {series && (
              <Link to={`/audiobooks?view=all&series=${encodeURIComponent(series.name)}&sort=series`} className="text-sm text-accent-400 hover:underline">
                {seriesLabel(series)}
              </Link>
            )}
            {info && <p className="text-sm text-fg-subtle">{info}</p>}
            {data.genres.length > 0 && (
              <div className="flex flex-wrap gap-1.5">
                {data.genres.slice(0, 6).map((g) => (
                  <Badge key={g} tone="neutral">
                    {g}
                  </Badge>
                ))}
              </div>
            )}
            {percent > 0 && (
              <div className="flex max-w-md flex-col gap-1">
                <BookProgress percent={percent} />
                <p className="text-xs text-fg-muted">
                  {data.progress?.finished ? t('Finished') : t('{percent}% listened · {time} left', { percent: Math.round(percent), time: formatLength(Math.max(0, left)) })}
                </p>
              </div>
            )}
            <Actions book={data} onIdentify={() => setIdentifying(true)} />
          </div>
        </section>

        {data.description && (
          <section className="flex flex-col gap-2">
            <h2 className="text-lg font-semibold">{t('Synopsis')}</h2>
            <p className={cn('whitespace-pre-line text-sm leading-relaxed text-fg-muted', !moreText && 'line-clamp-6')}>{data.description}</p>
            {data.description.length > 400 && (
              <Button variant="ghost" size="sm" className="self-start" onClick={() => setMoreText(!moreText)}>
                {moreText ? t('Show less') : t('Show more')}
              </Button>
            )}
          </section>
        )}

        <div className="grid gap-8 lg:grid-cols-2">
          <section className="flex flex-col gap-2">
            <h2 className="text-lg font-semibold">{t('Chapters')}</h2>
            <Chapters book={data} />
          </section>
          <div className="flex flex-col gap-8">
            <section className="flex flex-col gap-2">
              <h2 className="text-lg font-semibold">{t('Bookmarks')}</h2>
              <Bookmarks book={data} />
            </section>
            <section className="flex flex-col gap-2">
              <h2 className="flex items-center gap-2 text-lg font-semibold">
                <BookAudio className="size-4 text-fg-muted" /> {t('Files')}
              </h2>
              <p className="text-xs text-fg-subtle">{data.folderPath}</p>
              <ul className="flex flex-col rounded-xl border border-border text-sm">
                {data.tracks.map((tr) => (
                  <li key={tr.fileId} className="flex items-center gap-3 px-3 py-1.5">
                    <span className="min-w-0 flex-1 truncate">{tr.fileName}</span>
                    <span className="shrink-0 text-xs tabular-nums text-fg-muted">{tr.durationMs > 0 ? clock(tr.durationMs) : '—'}</span>
                  </li>
                ))}
              </ul>
              {data.error && <p className="text-xs text-warning">{data.error}</p>}
            </section>
          </div>
        </div>
      </div>
      {identifying && <IdentifyBookDialog book={data} onClose={() => setIdentifying(false)} />}
    </div>
  );
}

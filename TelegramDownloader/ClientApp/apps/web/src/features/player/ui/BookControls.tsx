import {
  Button,
  cn,
  Dialog,
  DialogContent,
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuLabel,
  DropdownMenuRadioGroup,
  DropdownMenuRadioItem,
  DropdownMenuTrigger,
  Field,
  IconButton,
  Input,
  toast
} from '@tfm/ui';
import { Bookmark, ChevronFirst, ChevronLast, RotateCcw, RotateCw } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { queryClient } from '@/lib/queryClient';
import { BOOK_SPEEDS, formatLength } from '../book';
import { useBookSession } from '../bookStore';
import { BOOK_SKIP_BACK_SECONDS, BOOK_SKIP_FORWARD_SECONDS, getEngine } from '../engine';
import { formatTime } from '../format';
import { usePlayer } from '../store';
import { PlayPauseButton } from './Controls';
import { SeekBar } from './SeekBar';
import type { BookNow } from './useBookNow';



const engine = () => getEngine();

/** Previous chapter · −15 s · play/pause · +30 s · next chapter. */
export function BookTransport({ size = 'md' }: { size?: 'md' | 'lg' }) {
  const big = size === 'lg';
  return (
    <div className={cn('flex items-center justify-center', big ? 'gap-4' : 'gap-2')}>
      <IconButton label={t('Previous chapter')} size={big ? 'md' : 'sm'} onClick={() => void engine().previousChapter()}>
        <ChevronFirst />
      </IconButton>
      <IconButton label={t('Back {count} seconds', { count: BOOK_SKIP_BACK_SECONDS })} size={big ? 'lg' : 'md'} onClick={() => engine().seekBy(-BOOK_SKIP_BACK_SECONDS)} className="relative text-fg">
        <RotateCcw />
        <span className="absolute text-[9px] font-bold">{BOOK_SKIP_BACK_SECONDS}</span>
      </IconButton>
      <PlayPauseButton size={big ? 'xl' : 'md'} />
      <IconButton label={t('Forward {count} seconds', { count: BOOK_SKIP_FORWARD_SECONDS })} size={big ? 'lg' : 'md'} onClick={() => engine().seekBy(BOOK_SKIP_FORWARD_SECONDS)} className="relative text-fg">
        <RotateCw />
        <span className="absolute text-[9px] font-bold">{BOOK_SKIP_FORWARD_SECONDS}</span>
      </IconButton>
      <IconButton label={t('Next chapter')} size={big ? 'md' : 'sm'} onClick={() => void engine().nextChapter()}>
        <ChevronLast />
      </IconButton>
    </div>
  );
}

/**
 * Seek bar over the current chapter (when it lies in the current track; else
 * over the track), with the time left in the chapter and in the book.
 */
export function BookSeek({ now, size = 'md' }: { now: BookNow; size?: 'sm' | 'md' }) {
  const duration = usePlayer((s) => s.duration);
  const rate = usePlayer((s) => s.rate) || 1;
  const trackEndMs = now.trackStartMs + (Number.isFinite(duration) ? duration * 1000 : 0);
  const chapter = now.chapter;
  // The chapter as a slice of the current track, in track seconds
  const within = chapter && chapter.startMs >= now.trackStartMs - 1 && chapter.endMs <= trackEndMs + 1000 && chapter.endMs > chapter.startMs;
  const start = within ? (chapter.startMs - now.trackStartMs) / 1000 : 0;
  const length = within ? (chapter.endMs - chapter.startMs) / 1000 : duration;
  const at = (now.positionMs - now.trackStartMs) / 1000 - start;
  const leftInBook = Math.max(0, now.book.durationMs - now.positionMs) / rate;
  return (
    <div className="flex flex-col gap-1.5">
      <SeekBar size={size} position={Math.max(0, at)} duration={length} onSeek={(s) => engine().seek(start + s)} label={t('Seek')} />
      <div className="flex justify-between text-xs tabular-nums text-fg-muted">
        <span>{formatTime(Math.max(0, at))}</span>
        {now.book.durationMs > 0 && <span className="truncate px-2">{t('{time} left in the book', { time: formatLength(leftInBook) })}</span>}
        <span>-{formatTime(Math.max(0, (length - at) / rate))}</span>
      </div>
    </div>
  );
}

export function SpeedMenu({ size = 'sm' }: { size?: 'sm' | 'md' }) {
  const rate = usePlayer((s) => s.rate) || 1;
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" size={size} aria-label={t('Playback speed')} title={t('Playback speed')} className={cn('px-2 tabular-nums', rate !== 1 && 'text-accent-400')}>
          {`${rate}×`}
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" side="top">
        <DropdownMenuLabel>{t('Playback speed')}</DropdownMenuLabel>
        <DropdownMenuRadioGroup value={String(rate)} onValueChange={(v) => usePlayer.getState().setRate(Number(v))}>
          {BOOK_SPEEDS.map((s) => (
            <DropdownMenuRadioItem key={s} value={String(s)}>
              {`${s}×`}
            </DropdownMenuRadioItem>
          ))}
        </DropdownMenuRadioGroup>
      </DropdownMenuContent>
    </DropdownMenu>
  );
}

/** The chapters of the book, the current one marked; a click goes there. */
export function ChaptersPanel({ now, className }: { now: BookNow; className?: string }) {
  const currentRef = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    currentRef.current?.scrollIntoView({ block: 'center' });
  }, [now.chapterIndex]);
  if (now.book.chapters.length === 0) return <p className={cn('p-4 text-sm text-fg-muted', className)}>{t('This book has no chapters.')}</p>;
  return (
    <ol className={cn('overflow-y-auto p-2', className)}>
      {now.book.chapters.map((c, i) => {
        const current = i === now.chapterIndex;
        return (
          <li key={`${i}-${c.startMs}`}>
            <button
              ref={current ? currentRef : undefined}
              type="button"
              onClick={() => void engine().seekBook(c.startMs)}
              aria-current={current ? 'true' : undefined}
              className={cn(
                'flex w-full items-center gap-3 rounded-xl px-3 py-2 text-left text-sm hover:bg-fg/5',
                current && 'bg-primary/10 font-semibold text-primary'
              )}
            >
              <span className="w-6 shrink-0 text-right text-xs tabular-nums text-fg-subtle">{i + 1}</span>
              <span className="min-w-0 flex-1 truncate">{c.title}</span>
              <span className="shrink-0 text-xs tabular-nums text-fg-muted">{formatTime((c.endMs - c.startMs) / 1000)}</span>
            </button>
          </li>
        );
      })}
    </ol>
  );
}

/** Adds a bookmark at the current position, with an optional note. */
export function BookmarkButton({ size = 'md' }: { size?: 'sm' | 'md' }) {
  const [open, setOpen] = useState<{ positionMs: number } | null>(null);
  const [note, setNote] = useState('');
  const [saving, setSaving] = useState(false);
  const bookId = useBookSession((s) => s.book?.id);

  const start = () => {
    const at = engine().bookPosition();
    if (at === null) return;
    setNote('');
    setOpen({ positionMs: at });
  };

  const save = async (e: FormEvent) => {
    e.preventDefault();
    if (!open || !bookId) return;
    setSaving(true);
    try {
      await api.audiobooks.addBookmark(bookId, open.positionMs, note.trim() || null);
      toast.success(t('Bookmark added at {time}', { time: formatTime(open.positionMs / 1000) }));
      void queryClient.invalidateQueries({ queryKey: ['audiobooks', 'book', bookId] });
      setOpen(null);
    } catch (err) {
      toast.error(t('Could not add the bookmark'), { description: errorMessage(err) });
    } finally {
      setSaving(false);
    }
  };

  return (
    <>
      <IconButton label={t('Add a bookmark')} size={size} onClick={start}>
        <Bookmark />
      </IconButton>
      {open && (
        <Dialog open onOpenChange={(o) => !o && setOpen(null)}>
          <DialogContent
            size="sm"
            title={t('Add a bookmark')}
            description={formatTime(open.positionMs / 1000)}
            footer={
              <>
                <Button variant="ghost" onClick={() => setOpen(null)}>
                  {t('Cancel')}
                </Button>
                <Button type="submit" form="tfm-book-bookmark" loading={saving}>
                  {t('Save')}
                </Button>
              </>
            }
          >
            <form id="tfm-book-bookmark" onSubmit={save}>
              <Field label={t('Note (optional)')}>
                {({ id }) => <Input id={id} autoFocus value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />}
              </Field>
            </form>
          </DialogContent>
        </Dialog>
      )}
    </>
  );
}

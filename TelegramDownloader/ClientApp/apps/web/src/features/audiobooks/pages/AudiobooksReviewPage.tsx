import type { ApiAudiobookDto } from '@tfm/api-client';
import { Badge, Button, EmptyState, SegmentedControl, Skeleton } from '@tfm/ui';
import { ArrowLeft, CheckCircle2, Search, TriangleAlert } from 'lucide-react';
import { useEffect, useState } from 'react';
import { Link } from 'react-router';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { BookCover } from '../components/BookCover';
import { IdentifyBookDialog } from '../components/IdentifyBookDialog';
import { isAudiobooksDisabled, statusLabel } from '../model';
import { useBook, useBookAction, useBooks } from '../queries';

type Status = 'review' | 'unmatched' | 'ignored';

function Identify({ id, onClose }: { id: string; onClose: () => void }) {
  const book = useBook(id);
  if (!book.data) return null;
  return <IdentifyBookDialog book={book.data} onClose={onClose} />;
}

function ReviewRow({ book, onIdentify }: { book: ApiAudiobookDto; onIdentify: () => void }) {
  const ignore = useBookAction(() => (book.status === 'ignored' ? api.audiobooks.unignore(book.id) : api.audiobooks.ignore(book.id)));
  return (
    <li className="flex items-center gap-3 rounded-xl border border-border p-3">
      <BookCover src={book.coverUrl} title={book.title} className="w-14 shrink-0 rounded-lg" />
      <div className="min-w-0 flex-1">
        <Link to={`/audiobooks/${encodeURIComponent(book.id)}`} className="block truncate font-medium text-fg hover:underline">
          {book.title}
        </Link>
        <p className="truncate text-xs text-fg-muted">{[book.authors.join(', '), book.folderPath].filter(Boolean).join(' · ')}</p>
        <p className="mt-1 flex items-center gap-2 text-xs">
          <Badge tone={book.status === 'review' ? 'warning' : 'neutral'}>{statusLabel(book.status)}</Badge>
          {book.status === 'review' && <span className="tabular-nums text-fg-subtle">{Math.round(book.confidence * 100)}%</span>}
        </p>
      </div>
      {book.status !== 'ignored' && (
        <Button size="sm" variant="secondary" icon={<Search />} onClick={onIdentify}>
          {t('Identify...')}
        </Button>
      )}
      <Button size="sm" variant="ghost" loading={ignore.isPending} onClick={() => ignore.mutate(undefined)}>
        {book.status === 'ignored' ? t('Show it again') : t('Ignore')}
      </Button>
    </li>
  );
}

/** Books whose identification deserves a look, the unidentified ones and the ignored ones. */
export default function AudiobooksReviewPage() {
  const [status, setStatus] = useState<Status>('review');
  const [identifying, setIdentifying] = useState<string | null>(null);
  const books = useBooks({ status, sortBy: 'title' });
  const items = books.data?.pages.flatMap((p) => p.items) ?? [];

  useEffect(() => {
    document.title = `${t('Review')} · ${t('Audiobooks')} · TFM`;
  }, []);

  return (
    <div className="mx-auto flex w-full max-w-4xl flex-col gap-5 p-4 pb-10 sm:p-6">
      <Button variant="ghost" size="sm" icon={<ArrowLeft />} asChild className="self-start">
        <Link to="/audiobooks">{t('Audiobooks')}</Link>
      </Button>
      <h1 className="text-2xl font-bold tracking-tight">{t('Review the audiobooks')}</h1>
      <SegmentedControl<Status>
        aria-label={t('Status')}
        value={status}
        onValueChange={setStatus}
        options={[
          { value: 'review', label: t('To review') },
          { value: 'unmatched', label: t('Not identified') },
          { value: 'ignored', label: t('Ignored') }
        ]}
      />
      {books.isPending ? (
        <div className="flex flex-col gap-2">
          {Array.from({ length: 5 }, (_, i) => (
            <Skeleton key={i} className="h-20 rounded-xl" />
          ))}
        </div>
      ) : books.isError ? (
        <EmptyState icon={<TriangleAlert />} title={isAudiobooksDisabled(books.error) ? t('Audiobooks are off') : t('Could not load the audiobooks')} description={errorMessage(books.error)} />
      ) : items.length === 0 ? (
        <EmptyState icon={<CheckCircle2 />} title={t('Nothing to review')} />
      ) : (
        <ul className="flex flex-col gap-2">
          {items.map((b) => (
            <ReviewRow key={b.id} book={b} onIdentify={() => setIdentifying(b.id)} />
          ))}
        </ul>
      )}
      {books.hasNextPage && (
        <Button variant="secondary" className="self-center" loading={books.isFetchingNextPage} onClick={() => void books.fetchNextPage()}>
          {t('Load more')}
        </Button>
      )}
      {identifying && <Identify id={identifying} onClose={() => setIdentifying(null)} />}
    </div>
  );
}

import type { ApiAudiobookDetailDto, ApiBookCandidateDto } from '@tfm/api-client';
import { Badge, Button, Dialog, DialogContent, EmptyState, Input, Skeleton } from '@tfm/ui';
import { useQuery } from '@tanstack/react-query';
import { ArrowUpRight, Search } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { formatLength } from '@/features/player/public';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { audiobookKeys, useBookAction } from '../queries';
import { BookCover } from './BookCover';

function Candidate({ c, onPick, picking }: { c: ApiBookCandidateDto; onPick: () => void; picking: boolean }) {
  return (
    <li className="flex gap-3 rounded-xl border border-border p-3">
      <BookCover src={c.coverUrl} title={c.title} className="w-16 shrink-0 rounded-lg" />
      <div className="min-w-0 flex-1">
        <p className="font-medium text-fg">
          {c.title}
          {c.subtitle && <span className="text-fg-muted"> · {c.subtitle}</span>}
        </p>
        <p className="truncate text-sm text-fg-muted">{c.authors.join(', ')}</p>
        {c.narrators.length > 0 && <p className="truncate text-xs text-fg-subtle">{t('Narrated by {names}', { names: c.narrators.join(', ') })}</p>}
        <p className="mt-1 flex flex-wrap items-center gap-2 text-xs text-fg-subtle">
          <Badge tone="neutral">{c.providerName}</Badge>
          {c.year && <span>{c.year}</span>}
          {c.durationMs ? <span>{formatLength(c.durationMs)}</span> : null}
          {c.series[0] && <span>{c.series[0].sequence ? `${c.series[0].name} #${c.series[0].sequence}` : c.series[0].name}</span>}
          {c.score !== null && <span className="tabular-nums">{Math.round(c.score * 100)}%</span>}
          {c.link && (
            <a href={c.link} target="_blank" rel="noopener noreferrer" className="inline-flex items-center gap-0.5 text-accent-400 hover:text-accent-300">
              {t('See at the source')} <ArrowUpRight className="size-3" />
            </a>
          )}
        </p>
      </div>
      <Button size="sm" className="self-center" onClick={onPick} loading={picking}>
        {t('This one')}
      </Button>
    </li>
  );
}

/** Searches the book sources and identifies the book with the result picked. */
export function IdentifyBookDialog({ book, onClose }: { book: ApiAudiobookDetailDto; onClose: () => void }) {
  const [title, setTitle] = useState(book.parsed.title || book.title);
  const [author, setAuthor] = useState(book.parsed.author ?? book.authors[0] ?? '');
  const [query, setQuery] = useState({ q: title, author });
  const results = useQuery({
    queryKey: audiobookKeys.search(book.id, query.q, query.author),
    queryFn: ({ signal }) => api.audiobooks.search({ q: query.q, author: query.author || undefined, bookId: book.id }, signal),
    enabled: query.q.trim().length > 0,
    staleTime: 5 * 60_000
  });
  const [picking, setPicking] = useState<string | null>(null);
  const identify = useBookAction((c: ApiBookCandidateDto) => api.audiobooks.identify(book.id, c.provider, c.providerId), t('Book identified'));

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setQuery({ q: title.trim(), author: author.trim() });
  };

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent size="lg" title={t('Identify the book')} description={t('Folder: {path}', { path: book.folderPath })}>
        <form onSubmit={submit} className="flex flex-wrap items-end gap-2">
          <Input aria-label={t('Title')} placeholder={t('Title')} value={title} onChange={(e) => setTitle(e.target.value)} className="min-w-48 flex-[2]" />
          <Input aria-label={t('Author')} placeholder={t('Author')} value={author} onChange={(e) => setAuthor(e.target.value)} className="min-w-40 flex-1" />
          <Button type="submit" icon={<Search />}>
            {t('Search')}
          </Button>
        </form>
        <div className="mt-4 max-h-[55vh] overflow-y-auto">
          {results.isFetching && !results.data ? (
            <div className="flex flex-col gap-2">
              {Array.from({ length: 4 }, (_, i) => (
                <Skeleton key={i} className="h-24 rounded-xl" />
              ))}
            </div>
          ) : results.isError ? (
            <p className="text-sm text-danger">{errorMessage(results.error)}</p>
          ) : (results.data ?? []).length === 0 ? (
            <EmptyState title={t('No results')} description={t('Try with fewer words, or only the title.')} />
          ) : (
            <ul className="flex flex-col gap-2">
              {results.data!.map((c) => (
                <Candidate
                  key={`${c.provider}:${c.providerId}`}
                  c={c}
                  picking={picking === `${c.provider}:${c.providerId}` && identify.isPending}
                  onPick={() => {
                    setPicking(`${c.provider}:${c.providerId}`);
                    identify.mutate(c, { onSuccess: onClose });
                  }}
                />
              ))}
            </ul>
          )}
        </div>
      </DialogContent>
    </Dialog>
  );
}

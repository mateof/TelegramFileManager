import type { ApiAudiobookGroupDto, AudiobooksQuery } from '@tfm/api-client';
import { Badge, Button, EmptyState, IconButton, Input, SegmentedControl, Select, Skeleton } from '@tfm/ui';
import { BookAudio, ChevronLeft, ChevronRight, ListChecks, Radar, Search, Settings, TriangleAlert, X } from 'lucide-react';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { BookCard } from '../components/BookCard';
import { BookCover } from '../components/BookCover';
import { isAudiobooksDisabled } from '../model';
import { useAuthors, useBookAction, useBooks, useContinueListening, useRecentBooks, useScanState, useSeries } from '../queries';

type View = 'home' | 'all' | 'authors' | 'series';
type SortBy = 'title' | 'author' | 'added' | 'lastPlayed' | 'duration' | 'series';
type ProgressFilter = 'any' | 'inProgress' | 'finished' | 'notStarted';

const GRID = 'grid grid-cols-[repeat(auto-fill,minmax(9.5rem,1fr))] gap-x-4 gap-y-6 sm:grid-cols-[repeat(auto-fill,minmax(11rem,1fr))]';
const ROW_CARD = 'w-36 shrink-0 snap-start sm:w-44';

function Row({ title, children, action }: { title: string; children: ReactNode; action?: ReactNode }) {
  const ref = useRef<HTMLDivElement>(null);
  const scroll = (dir: 1 | -1) => ref.current?.scrollBy({ left: dir * ref.current.clientWidth * 0.85, behavior: 'smooth' });
  return (
    <section className="flex flex-col gap-3">
      <div className="flex items-center justify-between gap-3">
        <h2 className="text-lg font-semibold tracking-tight text-fg">{title}</h2>
        <div className="flex items-center gap-1">
          {action}
          <IconButton size="sm" label={t('Scroll left')} onClick={() => scroll(-1)} className="hidden md:inline-flex">
            <ChevronLeft />
          </IconButton>
          <IconButton size="sm" label={t('Scroll right')} onClick={() => scroll(1)} className="hidden md:inline-flex">
            <ChevronRight />
          </IconButton>
        </div>
      </div>
      <div ref={ref} className="flex snap-x snap-mandatory gap-4 overflow-x-auto pb-3 pt-1 [scrollbar-width:none] [&::-webkit-scrollbar]:hidden">
        {children}
      </div>
    </section>
  );
}

function Disabled() {
  return (
    <EmptyState
      icon={<BookAudio />}
      title={t('Audiobooks are off')}
      description={t('Enable them in the settings to find the audiobooks of your channels.')}
      action={
        <Button asChild>
          <Link to="/settings/audiobooks">{t('Audiobook settings')}</Link>
        </Button>
      }
    />
  );
}

function ScanButton() {
  const scan = useScanState();
  const start = useBookAction(() => api.audiobooks.scan({}), t('Audiobook scan started'));
  const s = scan.data;
  if (s?.running) {
    return (
      <Badge tone="info" dot>
        {s.booksToProcess > 0 ? t('Scanning {done}/{total}', { done: s.booksProcessed, total: s.booksToProcess }) : t('Scanning...')}
      </Badge>
    );
  }
  return (
    <Button size="sm" variant="secondary" icon={<Radar />} loading={start.isPending} onClick={() => start.mutate(undefined)}>
      {t('Scan')}
    </Button>
  );
}

function Home({ onSeeAll }: { onSeeAll: () => void }) {
  const cont = useContinueListening();
  const recent = useRecentBooks();
  if (recent.isPending) {
    return (
      <div className={GRID}>
        {Array.from({ length: 8 }, (_, i) => (
          <Skeleton key={i} className="aspect-square rounded-xl" />
        ))}
      </div>
    );
  }
  if (recent.isError) {
    if (isAudiobooksDisabled(recent.error)) return <Disabled />;
    return (
      <EmptyState
        icon={<TriangleAlert />}
        title={t('Could not load the audiobooks')}
        description={errorMessage(recent.error)}
        action={<Button onClick={() => void recent.refetch()}>{t('Retry')}</Button>}
      />
    );
  }
  if ((recent.data ?? []).length === 0 && (cont.data ?? []).length === 0) {
    return (
      <EmptyState
        icon={<BookAudio />}
        title={t('No audiobooks yet')}
        description={t('Put them in a folder called Audiolibros or Audiobooks (one folder per book), or mark a folder as Audiobooks in the folder rules of the library settings, then scan. .m4b files are found anywhere.')}
        action={<ScanButton />}
      />
    );
  }
  return (
    <div className="flex flex-col gap-8">
      {(cont.data ?? []).length > 0 && (
        <Row title={t('Continue listening')}>
          {cont.data!.map((b) => (
            <BookCard key={b.id} book={b} className={ROW_CARD} showProgressText />
          ))}
        </Row>
      )}
      <Row
        title={t('Recently added')}
        action={
          <Button size="sm" variant="ghost" onClick={onSeeAll}>
            {t('See all')}
            <ChevronRight />
          </Button>
        }
      >
        {(recent.data ?? []).map((b) => (
          <BookCard key={b.id} book={b} className={ROW_CARD} />
        ))}
      </Row>
    </div>
  );
}

function AllBooks({ query }: { query: AudiobooksQuery }) {
  const books = useBooks(query);
  const items = books.data?.pages.flatMap((p) => p.items) ?? [];
  const sentinel = useRef<HTMLDivElement>(null);
  const { hasNextPage, isFetchingNextPage, fetchNextPage } = books;
  useEffect(() => {
    const el = sentinel.current;
    if (!el || !hasNextPage) return;
    const io = new IntersectionObserver((entries) => {
      if (entries.some((e) => e.isIntersecting) && !isFetchingNextPage) void fetchNextPage();
    });
    io.observe(el);
    return () => io.disconnect();
  }, [hasNextPage, isFetchingNextPage, fetchNextPage]);

  if (books.isError) {
    if (isAudiobooksDisabled(books.error)) return <Disabled />;
    return <EmptyState icon={<TriangleAlert />} title={t('Could not load the audiobooks')} description={errorMessage(books.error)} />;
  }
  if (books.isPending) {
    return (
      <div className={GRID}>
        {Array.from({ length: 12 }, (_, i) => (
          <Skeleton key={i} className="aspect-square rounded-xl" />
        ))}
      </div>
    );
  }
  if (items.length === 0) return <EmptyState icon={<BookAudio />} title={t('No books match')} />;
  const total = books.data?.pages[0]?.page.totalItems ?? items.length;
  return (
    <div className="flex flex-col gap-3">
      <p className="text-xs text-fg-muted">{t('{count} books', { count: total })}</p>
      <div className={GRID}>
        {items.map((b) => (
          <BookCard key={b.id} book={b} showProgressText />
        ))}
      </div>
      <div ref={sentinel} className="h-8" />
    </div>
  );
}

function Groups({ groups, loading, error, onPick }: { groups: ApiAudiobookGroupDto[] | undefined; loading: boolean; error: unknown; onPick: (name: string) => void }) {
  if (error) return isAudiobooksDisabled(error) ? <Disabled /> : <EmptyState icon={<TriangleAlert />} title={t('Could not load the audiobooks')} description={errorMessage(error)} />;
  if (loading) {
    return (
      <div className={GRID}>
        {Array.from({ length: 8 }, (_, i) => (
          <Skeleton key={i} className="aspect-square rounded-xl" />
        ))}
      </div>
    );
  }
  if (!groups || groups.length === 0) return <EmptyState icon={<BookAudio />} title={t('Nothing here yet')} />;
  return (
    <div className={GRID}>
      {groups.map((g) => (
        <button key={g.name} type="button" onClick={() => onPick(g.name)} className="group flex flex-col gap-2 rounded-xl text-left outline-none focus-visible:ring-2 focus-visible:ring-ring">
          <BookCover src={g.coverUrl} title={g.name} className="w-full rounded-xl shadow-soft transition-transform group-hover:-translate-y-1" />
          <span className="min-w-0 px-0.5">
            <span className="block truncate text-sm font-medium text-fg">{g.name}</span>
            <span className="block text-xs text-fg-subtle">{t('{count} books', { count: g.count })}</span>
          </span>
        </button>
      ))}
    </div>
  );
}

/** Audiobooks: continue listening, every book (search, sort, filters), authors and series. */
export default function AudiobooksPage() {
  const [params, setParams] = useSearchParams();
  const view = (params.get('view') as View | null) ?? 'home';
  const author = params.get('author') ?? undefined;
  const series = params.get('series') ?? undefined;
  const sortBy = (params.get('sort') as SortBy | null) ?? (series ? 'series' : 'title');
  const progress = (params.get('progress') as ProgressFilter | null) ?? 'any';
  const [search, setSearch] = useState(params.get('q') ?? '');
  const authors = useAuthors(view === 'authors');
  const seriesList = useSeries(view === 'series');

  useEffect(() => {
    document.title = `${t('Audiobooks')} · TFM`;
  }, []);

  // The search goes to the URL after a short pause
  useEffect(() => {
    const id = setTimeout(() => {
      const current = params.get('q') ?? '';
      if (search.trim() === current) return;
      const next = new URLSearchParams(params);
      if (search.trim()) {
        next.set('q', search.trim());
        next.set('view', 'all');
      } else next.delete('q');
      setParams(next, { replace: true });
    }, 400);
    return () => clearTimeout(id);
  }, [search, params, setParams]);

  const go = (changes: Record<string, string | null>) => {
    const next = new URLSearchParams(params);
    for (const [k, v] of Object.entries(changes)) {
      if (v === null) next.delete(k);
      else next.set(k, v);
    }
    setParams(next);
  };

  const query: AudiobooksQuery = {
    search: params.get('q') ?? undefined,
    author,
    series,
    sortBy,
    progress: progress === 'any' ? undefined : progress
  };

  return (
    <div className="mx-auto flex w-full max-w-7xl flex-col gap-5 p-4 pb-10 sm:p-6 lg:px-10">
      <header className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-3">
          <BookAudio className="size-7 text-accent-400" aria-hidden />
          <h1 className="text-2xl font-bold tracking-tight">{t('Audiobooks')}</h1>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <ScanButton />
          <Button size="sm" variant="ghost" icon={<ListChecks />} asChild>
            <Link to="/audiobooks/review">{t('Review')}</Link>
          </Button>
          <IconButton size="sm" label={t('Audiobook settings')} asChild>
            <Link to="/settings/audiobooks">
              <Settings />
            </Link>
          </IconButton>
        </div>
      </header>

      <div className="flex flex-wrap items-center gap-3">
        <SegmentedControl<View>
          aria-label={t('View')}
          value={view}
          onValueChange={(v) => go({ view: v, author: null, series: null, sort: null })}
          options={[
            { value: 'home', label: t('Home') },
            { value: 'all', label: t('All') },
            { value: 'authors', label: t('Authors') },
            { value: 'series', label: t('Series') }
          ]}
        />
        <Input
          leading={<Search />}
          trailing={
            search ? (
              <IconButton size="sm" label={t('Clear')} onClick={() => setSearch('')}>
                <X />
              </IconButton>
            ) : undefined
          }
          placeholder={t('Title, author, narrator, series...')}
          aria-label={t('Search audiobooks')}
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          className="min-w-56 flex-1 sm:max-w-sm"
        />
      </div>

      {view === 'all' && (
        <div className="flex flex-wrap items-center gap-2">
          {author && (
            <Badge tone="accent">
              {t('Author: {name}', { name: author })}
              <button type="button" aria-label={t('Clear')} onClick={() => go({ author: null })} className="ml-1">
                <X className="size-3" />
              </button>
            </Badge>
          )}
          {series && (
            <Badge tone="accent">
              {t('Series: {name}', { name: series })}
              <button type="button" aria-label={t('Clear')} onClick={() => go({ series: null })} className="ml-1">
                <X className="size-3" />
              </button>
            </Badge>
          )}
          <Select<SortBy>
            aria-label={t('Sort by')}
            size="sm"
            value={sortBy}
            onValueChange={(v) => go({ sort: v })}
            options={[
              { value: 'title', label: t('Title') },
              { value: 'author', label: t('Author') },
              { value: 'series', label: t('Series order') },
              { value: 'added', label: t('Recently added') },
              { value: 'lastPlayed', label: t('Recently played') },
              { value: 'duration', label: t('Length') }
            ]}
            className="w-48"
          />
          <Select<ProgressFilter>
            aria-label={t('Progress')}
            size="sm"
            value={progress}
            onValueChange={(v) => go({ progress: v === 'any' ? null : v })}
            options={[
              { value: 'any', label: t('Any progress') },
              { value: 'inProgress', label: t('In progress') },
              { value: 'notStarted', label: t('Not started') },
              { value: 'finished', label: t('Finished') }
            ]}
            className="w-44"
          />
        </div>
      )}

      {view === 'home' && <Home onSeeAll={() => go({ view: 'all', sort: 'added' })} />}
      {view === 'all' && <AllBooks query={query} />}
      {view === 'authors' && <Groups groups={authors.data} loading={authors.isPending} error={authors.error} onPick={(name) => go({ view: 'all', author: name, sort: 'series' })} />}
      {view === 'series' && <Groups groups={seriesList.data} loading={seriesList.isPending} error={seriesList.error} onPick={(name) => go({ view: 'all', series: name, sort: 'series' })} />}
    </div>
  );
}

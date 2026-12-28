import type { LibraryItemsSortBy, LibrarySection, LibraryWatchFilter } from '@tfm/api-client';
import { Button, EmptyState, IconButton, Input, Select, Spinner } from '@tfm/ui';
import { ArrowDownWideNarrow, ArrowUpNarrowWide, Clapperboard, Dices, Files, Film, FilterX, Save, Search, SearchX, Sparkles, Telescope, TriangleAlert, Tv, X } from 'lucide-react';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { toast } from '@tfm/ui';
import { Navigate, useNavigate, useParams, useSearchParams } from 'react-router';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { useServerFeature } from '@/lib/useServerFeature';
import { PageHeader } from '@/shell/PageHeader';
import { PosterCard, PosterSkeleton } from '../components/Cards';
import { LibraryDisabled, LibraryNav } from '../components/LibraryChrome';
import { SurpriseDialog } from '../components/SurpriseDialog';
import { NewListDialog } from '../components/ListControls';
import { listFilterOf } from '../lists';
import '../library.css';
import { activeFilterCount, decades, formatRuntime, isLibraryDisabled, itemsFilters, parseBrowseFilters, RATING_STEPS, RUNTIME_STEPS } from '../libraryModel';
import { useGenres, useItemsInfinite, useLibraryStats } from '../queries';

const SECTIONS: Record<string, LibrarySection | 'all'> = { movies: 'movie', series: 'series', documentaries: 'documentary', all: 'all' };
const ANY = '__any';

export default function LibrarySectionPage() {
  const { section = '' } = useParams();
  const kind = SECTIONS[section];
  if (!kind) return <Navigate to="/library" replace />;
  return <Browse key={section} kind={kind} />;
}

function Browse({ kind }: { kind: LibrarySection | 'all' }) {
  const [params, setParams] = useSearchParams();
  const filters = parseBrowseFilters(params, kind);
  const apiKind = kind === 'all' ? undefined : kind;
  const stats = useLibraryStats();
  const genres = useGenres(apiKind);
  const [text, setText] = useState(filters.search);
  const [surprise, setSurprise] = useState(false);
  const [saving, setSaving] = useState(false);
  // Came from a smart list to change its filter: save it back there
  const listId = params.get('list');
  const qc = useQueryClient();
  const navigate = useNavigate();
  const saveToList = useMutation({
    mutationFn: () => api.library.updateList(listId!, { filter: listFilterOf(filters) }),
    onSuccess: () => {
      toast.success(t('Filter saved in the list'));
      void qc.invalidateQueries({ queryKey: ['library'] });
      void navigate(`/library/lists/${encodeURIComponent(listId!)}`);
    },
    onError: (error) => toast.error(t('Could not change the list'), { description: errorMessage(error) })
  });

  const update = (patch: Record<string, string | null>) =>
    setParams(
      (prev) => {
        const next = new URLSearchParams(prev);
        for (const [k, v] of Object.entries(patch)) {
          if (v) next.set(k, v);
          else next.delete(k);
        }
        return next;
      },
      { replace: true }
    );

  useEffect(() => {
    if (text.trim() === filters.search) return;
    const id = window.setTimeout(() => update({ q: text.trim() || null }), 350);
    return () => window.clearTimeout(id);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [text]);

  const canFindDuplicates = useServerFeature('library.duplicates');
  const narrow = itemsFilters(filters);
  const items = useItemsInfinite({
    kind: apiKind,
    genre: filters.genre ?? undefined,
    search: filters.search || undefined,
    sortBy: filters.sortBy,
    sortDescending: filters.desc,
    ...narrow
  });

  const list = items.data?.pages.flatMap((p) => p.items) ?? [];
  const total = items.data?.pages[0]?.page.totalItems ?? 0;
  const active = activeFilterCount(filters);

  // Infinite scroll
  const sentinel = useRef<HTMLDivElement>(null);
  const { hasNextPage, isFetchingNextPage, fetchNextPage } = items;
  useEffect(() => {
    const el = sentinel.current;
    if (!el || !hasNextPage || isFetchingNextPage || typeof IntersectionObserver === 'undefined') return;
    const io = new IntersectionObserver((e) => e.some((x) => x.isIntersecting) && void fetchNextPage(), { rootMargin: '800px 0px' });
    io.observe(el);
    return () => io.disconnect();
  }, [hasNextPage, isFetchingNextPage, fetchNextPage]);

  if (stats.data?.enabled === false || isLibraryDisabled(items.error)) return <LibraryDisabled />;

  const title = kind === 'movie' ? t('Movies') : kind === 'series' ? t('Series') : kind === 'documentary' ? t('Documentaries') : t('All titles');
  const icon = kind === 'movie' ? <Film /> : kind === 'series' ? <Tv /> : kind === 'documentary' ? <Telescope /> : <Clapperboard />;
  const sortOptions: { value: LibraryItemsSortBy; label: string }[] = [
    { value: 'added', label: t('Date added') },
    { value: 'title', label: t('Title') },
    { value: 'year', label: t('Year') },
    { value: 'rating', label: t('Rating') },
    { value: 'lastPlayed', label: t('Last played') }
  ];

  return (
    <div className="tfm-library mx-auto flex w-full max-w-[1600px] flex-col gap-5 p-4 sm:p-6 lg:p-8">
      <LibraryNav reviewCount={stats.data?.files?.['review']} />
      <PageHeader
        title={title}
        icon={icon}
        description={items.isSuccess ? t('{count} titles', { count: total }) : undefined}
        actions={
          <div className="flex flex-wrap gap-2">
            {listId ? (
              <Button icon={<Save />} loading={saveToList.isPending} onClick={() => saveToList.mutate()}>
                {t('Save the filter in the list')}
              </Button>
            ) : (
              <Button variant="secondary" icon={<Sparkles />} onClick={() => setSaving(true)}>
                {t('Save as a smart list')}
              </Button>
            )}
            <Button variant="secondary" icon={<Dices />} onClick={() => setSurprise(true)}>
              {t('Surprise me')}
            </Button>
          </div>
        }
      />

      <div className="glass flex flex-wrap items-center gap-2 rounded-2xl border border-border p-2.5 shadow-soft">
        <Input
          className="min-w-48 flex-1"
          value={text}
          onChange={(e) => setText(e.target.value)}
          placeholder={t('Search titles...')}
          aria-label={t('Search titles')}
          leading={<Search className="size-4" />}
          trailing={
            text ? (
              <IconButton size="xs" label={t('Clear')} onClick={() => setText('')}>
                <X />
              </IconButton>
            ) : undefined
          }
        />
        <Select
          aria-label={t('Genre')}
          className="w-44"
          value={filters.genre ?? ANY}
          onValueChange={(v) => update({ genre: v === ANY ? null : v })}
          options={[{ value: ANY, label: t('All genres') }, ...(genres.data ?? []).map((g) => ({ value: g.name, label: `${g.name} (${g.count})` }))]}
        />
        <Select
          aria-label={t('Decade')}
          className="w-36"
          value={filters.decade ? String(filters.decade) : ANY}
          onValueChange={(v) => update({ decade: v === ANY ? null : v })}
          options={[{ value: ANY, label: t('Any year') }, ...decades().map((d) => ({ value: String(d), label: `${d}s` }))]}
        />
        <Select
          aria-label={t('Rating')}
          className="w-36"
          value={filters.minRating ? String(filters.minRating) : ANY}
          onValueChange={(v) => update({ rating: v === ANY ? null : v })}
          options={[{ value: ANY, label: t('Any rating') }, ...RATING_STEPS.map((r) => ({ value: String(r), label: t('{rating}+ rating', { rating: r }) }))]}
        />
        <Select
          aria-label={t('Duration')}
          className="w-40"
          value={filters.maxRuntime ? String(filters.maxRuntime) : ANY}
          onValueChange={(v) => update({ runtime: v === ANY ? null : v })}
          options={[{ value: ANY, label: t('Any duration') }, ...RUNTIME_STEPS.map((m) => ({ value: String(m), label: t('Up to {duration}', { duration: formatRuntime(m) }) }))]}
        />
        <Select<LibraryWatchFilter | typeof ANY>
          aria-label={t('Watched state')}
          className="w-40"
          value={filters.watch ?? ANY}
          onValueChange={(v) => update({ watch: v === ANY ? null : v })}
          options={[
            { value: ANY, label: t('Watched or not') },
            { value: 'unwatched', label: t('Not watched') },
            { value: 'inProgress', label: t('In progress') },
            { value: 'watched', label: t('Watched') }
          ]}
        />
        {canFindDuplicates && (
          <Button
            variant={filters.duplicates ? 'soft' : 'secondary'}
            icon={<Files />}
            aria-pressed={filters.duplicates}
            title={t('Only titles with several files for the same movie or episode')}
            onClick={() => update({ duplicates: filters.duplicates ? null : '1' })}
          >
            {t('Repeated files')}
          </Button>
        )}
        <Select<LibraryItemsSortBy>
          aria-label={t('Sort by')}
          className="w-40"
          value={filters.sortBy}
          onValueChange={(v) => update({ sort: v, dir: null })}
          options={sortOptions}
        />
        <IconButton
          label={filters.desc ? t('Descending') : t('Ascending')}
          variant="secondary"
          onClick={() => update({ dir: filters.desc ? 'asc' : 'desc' })}
        >
          {filters.desc ? <ArrowDownWideNarrow /> : <ArrowUpNarrowWide />}
        </IconButton>
        {active > 0 && (
          <Button variant="ghost" size="sm" icon={<FilterX />} onClick={() => update({ decade: null, rating: null, runtime: null, watch: null, duplicates: null })}>
            {t('Clear filters')}
          </Button>
        )}
      </div>
      <NewListDialog open={saving} onClose={() => setSaving(false)} filter={listFilterOf(filters)} />
      <SurpriseDialog
        open={surprise}
        onClose={() => setSurprise(false)}
        query={{ kind: apiKind, genre: filters.genre ?? undefined, ...narrow, watch: filters.watch ?? 'unwatched' }}
      />

      {items.isPending ? (
        <Grid>
          {Array.from({ length: 18 }, (_, i) => (
            <PosterSkeleton key={i} />
          ))}
        </Grid>
      ) : items.isError ? (
        <EmptyState
          icon={<TriangleAlert />}
          title={t('Could not load the library')}
          description={errorMessage(items.error)}
          action={<Button onClick={() => void items.refetch()}>{t('Retry')}</Button>}
        />
      ) : list.length === 0 && !hasNextPage ? (
        <EmptyState icon={<SearchX />} title={t('No titles')} description={t('Nothing matches these filters.')} />
      ) : (
        <Grid>
          {list.map((item, i) => (
            <PosterCard key={item.id} item={item} showFiles={filters.duplicates} className="animate-fade-in" style={{ animationDelay: `${Math.min(i % 60, 20) * 20}ms` }} />
          ))}
        </Grid>
      )}
      <div ref={sentinel} className="flex h-12 items-center justify-center">
        {isFetchingNextPage && <Spinner size="sm" />}
      </div>
    </div>
  );
}

function Grid({ children }: { children: ReactNode }) {
  return <div className="grid grid-cols-[repeat(auto-fill,minmax(8.5rem,1fr))] gap-x-4 gap-y-6 sm:grid-cols-[repeat(auto-fill,minmax(10rem,1fr))]">{children}</div>;
}

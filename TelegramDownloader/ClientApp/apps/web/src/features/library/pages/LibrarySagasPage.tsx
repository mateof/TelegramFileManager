import type { ApiLibrarySagaDto } from '@tfm/api-client';
import { Badge, EmptyState, Input, Skeleton } from '@tfm/ui';
import { useQuery } from '@tanstack/react-query';
import { Check, Layers, Search, TriangleAlert } from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { PageHeader } from '@/shell/PageHeader';
import { LibraryImage } from '../components/LibraryImage';
import { LibraryNav } from '../components/LibraryChrome';
import '../library.css';

/** `/library/sagas`: the sagas of the library (TMDB collections with movies in it). */
export default function LibrarySagasPage() {
  const sagas = useQuery({ queryKey: ['library', 'sagas'], queryFn: ({ signal }) => api.library.sagas(signal), staleTime: 2 * 60_000 });
  const [filter, setFilter] = useState('');
  const shown = useMemo(() => {
    const q = filter.trim().toLowerCase();
    return (sagas.data ?? []).filter((s) => !q || s.name.toLowerCase().includes(q));
  }, [sagas.data, filter]);

  useEffect(() => {
    document.title = `${t('Sagas')} · TFM`;
  }, []);

  return (
    <div className="tfm-library mx-auto flex w-full max-w-[1600px] flex-col gap-5 p-4 sm:p-6 lg:p-8">
      <LibraryNav />
      <PageHeader
        title={t('Sagas')}
        icon={<Layers />}
        description={sagas.data ? t('{count} sagas', { count: sagas.data.length }) : undefined}
        actions={<Input value={filter} onChange={(e) => setFilter(e.target.value)} placeholder={t('Search sagas...')} aria-label={t('Search sagas')} leading={<Search className="size-4" />} className="w-64" />}
      />
      {sagas.isPending ? (
        <div className="grid grid-cols-[repeat(auto-fill,minmax(8.5rem,1fr))] gap-x-4 gap-y-6 sm:grid-cols-[repeat(auto-fill,minmax(10rem,1fr))]">
          {Array.from({ length: 12 }, (_, i) => (
            <Skeleton key={i} className="aspect-[2/3] rounded-xl" />
          ))}
        </div>
      ) : sagas.isError ? (
        <EmptyState icon={<TriangleAlert />} title={t('Could not load the sagas')} description={errorMessage(sagas.error)} />
      ) : shown.length === 0 ? (
        <EmptyState icon={<Layers />} title={t('No sagas')} description={t('Movies that belong to a saga (like Alien or Shrek) appear here once identified.')} />
      ) : (
        <div className="grid grid-cols-[repeat(auto-fill,minmax(8.5rem,1fr))] gap-x-4 gap-y-6 sm:grid-cols-[repeat(auto-fill,minmax(10rem,1fr))]">
          {shown.map((s) => (
            <SagaCard key={s.id} saga={s} />
          ))}
        </div>
      )}
    </div>
  );
}

function SagaCard({ saga }: { saga: ApiLibrarySagaDto }) {
  const years = saga.firstYear ? (saga.lastYear && saga.lastYear !== saga.firstYear ? `${saga.firstYear}–${saga.lastYear}` : String(saga.firstYear)) : null;
  const done = saga.owned > 0 && saga.watched >= saga.owned;
  return (
    <Link to={`/library/collections/${encodeURIComponent(saga.id)}`} className="group flex flex-col gap-2 rounded-xl outline-none focus-visible:ring-2 focus-visible:ring-ring" title={saga.name}>
      <div className="relative overflow-hidden rounded-xl shadow-soft ring-1 ring-white/5 transition-transform duration-300 group-hover:-translate-y-1">
        <LibraryImage src={saga.posterUrl} alt={saga.name} size="w342" className="aspect-[2/3] w-full" />
        <Badge tone="neutral" className="absolute bottom-2 left-2 bg-black/60 text-white backdrop-blur-sm">
          {t('{count} movies', { count: saga.owned })}
        </Badge>
        {done && (
          <span className="absolute right-2 top-2 flex size-6 items-center justify-center rounded-full bg-primary text-on-accent shadow-soft" title={t('Watched')}>
            <Check className="size-3.5" strokeWidth={3} />
          </span>
        )}
      </div>
      <div className="px-0.5">
        <p className="truncate text-sm font-medium text-fg">{saga.name}</p>
        <p className="text-xs text-fg-muted">{[years, saga.watched > 0 && !done ? t('{watched} of {owned} watched', { watched: saga.watched, owned: saga.owned }) : null].filter(Boolean).join(' · ')}</p>
      </div>
    </Link>
  );
}

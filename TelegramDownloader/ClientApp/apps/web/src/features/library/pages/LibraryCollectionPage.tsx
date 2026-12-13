import type { ApiLibraryCollectionPartDto } from '@tfm/api-client';
import { Button, EmptyState, Skeleton } from '@tfm/ui';
import { ArrowLeft, Layers, TriangleAlert } from 'lucide-react';
import { useEffect } from 'react';
import { useNavigate, useParams } from 'react-router';
import { t } from '@/i18n';
import { errorMessage } from '@/lib/api';
import { PosterCard, PosterSkeleton } from '../components/Cards';
import { LibraryDisabled } from '../components/LibraryChrome';
import { LibraryImage } from '../components/LibraryImage';
import '../library.css';
import { isLibraryDisabled } from '../libraryModel';
import { useCollection } from '../queries';

/** `/library/collections/:id`: a saga, every movie of it in release order; those not in the library are greyed. */
export default function LibraryCollectionPage() {
  const { id = '' } = useParams();
  const collection = useCollection(id);
  const navigate = useNavigate();
  const data = collection.data;

  useEffect(() => {
    if (data) document.title = `${data.name} · TFM`;
  }, [data]);

  if (isLibraryDisabled(collection.error)) return <LibraryDisabled />;
  if (collection.isError) {
    return (
      <div className="mx-auto max-w-3xl p-6">
        <EmptyState
          icon={<TriangleAlert />}
          title={t('Could not load the saga')}
          description={errorMessage(collection.error)}
          action={<Button onClick={() => void collection.refetch()}>{t('Retry')}</Button>}
        />
      </div>
    );
  }

  return (
    <div className="tfm-library flex min-h-full shrink-0 flex-col pb-12">
      <section className="relative isolate overflow-hidden">
        {data && <LibraryImage src={data.backdropUrl ?? data.posterUrl} alt="" size="w1280" eager className="absolute inset-0 -z-10 size-full" />}
        <div className="absolute inset-0 -z-10 bg-gradient-to-r from-black/90 via-black/60 to-black/30" />
        <div className="absolute inset-0 -z-10 bg-gradient-to-t from-bg via-transparent to-transparent light:hidden" />
        <div className="mx-auto flex w-full max-w-6xl flex-col gap-5 px-4 pb-10 pt-5 text-white sm:px-6 lg:px-10">
          <button type="button" onClick={() => void navigate(-1)} className="inline-flex w-fit items-center gap-1.5 rounded-full bg-black/30 px-3 py-1.5 text-sm text-white/80 backdrop-blur-md hover:text-white">
            <ArrowLeft className="size-4" />
            {t('Back')}
          </button>
          {data ? (
            <div className="flex flex-col gap-3">
              <p className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-white/70">
                <Layers className="size-3.5" />
                {t('Saga')}
              </p>
              <h1 className="text-3xl font-bold tracking-tight drop-shadow-lg sm:text-4xl">{data.name}</h1>
              <p className="text-sm text-white/80">{t('You have {owned} of {total} movies', { owned: data.owned, total: data.total })}</p>
              {data.overview && <p className="max-w-3xl text-sm leading-relaxed text-white/85 sm:text-base">{data.overview}</p>}
            </div>
          ) : (
            <div className="flex flex-col gap-3">
              <Skeleton className="h-10 w-72" />
              <Skeleton className="h-4 w-48" />
            </div>
          )}
        </div>
      </section>

      <div className="mx-auto grid w-full max-w-6xl grid-cols-[repeat(auto-fill,minmax(8.5rem,1fr))] gap-x-4 gap-y-6 px-4 sm:grid-cols-[repeat(auto-fill,minmax(10rem,1fr))] sm:px-6 lg:px-10">
        {data
          ? data.parts.map((p) => (p.item ? <PosterCard key={p.providerId} item={p.item} /> : <MissingPart key={p.providerId} part={p} />))
          : Array.from({ length: 4 }, (_, i) => <PosterSkeleton key={i} />)}
      </div>
    </div>
  );
}

/** A movie of the saga that is not in the library. */
function MissingPart({ part }: { part: ApiLibraryCollectionPartDto }) {
  const upcoming = part.releaseDate ? new Date(part.releaseDate) > new Date() : part.year == null;
  return (
    <div className="flex flex-col gap-2" title={part.overview ?? part.title}>
      <div className="relative overflow-hidden rounded-xl ring-1 ring-dashed ring-border">
        <LibraryImage src={part.posterUrl} alt={part.title} size="w342" className="aspect-[2/3] w-full opacity-40 grayscale" />
        <span className="absolute inset-x-2 bottom-2 rounded-md bg-black/70 px-2 py-1 text-center text-[11px] font-semibold text-white backdrop-blur-sm">
          {upcoming ? t('Not released yet') : t('Not in your library')}
        </span>
      </div>
      <div className="min-w-0 px-0.5">
        <p className="truncate text-sm font-medium text-fg-muted">{part.title}</p>
        {part.year && <p className="text-xs text-fg-subtle">{part.year}</p>}
      </div>
    </div>
  );
}

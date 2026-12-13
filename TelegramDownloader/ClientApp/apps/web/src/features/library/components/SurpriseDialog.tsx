import { isApiError, type LibraryRandomQuery } from '@tfm/api-client';
import { Button, Dialog, DialogContent, EmptyState, Skeleton } from '@tfm/ui';
import { useMutation } from '@tanstack/react-query';
import { Dices, Info, Play, SearchX } from 'lucide-react';
import { useEffect } from 'react';
import { useNavigate } from 'react-router';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { formatRuntime } from '../libraryModel';
import { playItem } from '../playback';
import { RatingBadge } from './Cards';
import { LibraryImage } from './LibraryImage';

/**
 * "Surprise me": a title at random among those of the filters (unwatched by
 * default), with buttons to open it, play it or pick another one.
 */
export function SurpriseDialog({ open, onClose, query }: { open: boolean; onClose: () => void; query: LibraryRandomQuery }) {
  const navigate = useNavigate();
  const pick = useMutation({ mutationFn: (exclude?: string) => api.library.random({ ...query, exclude }) });
  const { mutate, reset } = pick;

  useEffect(() => {
    if (open) mutate(undefined);
    else reset();
  }, [open, mutate, reset]);

  const item = pick.data;
  const nothing = isApiError(pick.error) && pick.error.status === 404;

  return (
    <Dialog open={open} onOpenChange={(o) => !o && onClose()}>
      <DialogContent size="lg" title={t('Surprise me')} description={t('A title at random among those of the filters (the unwatched ones, unless you choose otherwise).')}>
        <div className="p-4 pt-0 sm:p-6 sm:pt-0">
          {pick.isPending ? (
            <div className="flex gap-4">
              <Skeleton className="aspect-[2/3] w-32 shrink-0 rounded-xl" />
              <div className="flex flex-1 flex-col gap-2">
                <Skeleton className="h-6 w-2/3" />
                <Skeleton className="h-4 w-1/3" />
                <Skeleton className="h-20 w-full" />
              </div>
            </div>
          ) : nothing ? (
            <EmptyState icon={<SearchX />} title={t('Nothing to suggest')} description={t('No title matches these filters.')} />
          ) : pick.isError ? (
            <EmptyState icon={<SearchX />} title={t('Could not pick a title')} description={errorMessage(pick.error)} />
          ) : item ? (
            <div className="flex animate-fade-in gap-4">
              <LibraryImage src={item.posterUrl} alt={item.title} size="w342" eager className="aspect-[2/3] w-28 shrink-0 rounded-xl shadow-soft sm:w-36" />
              <div className="flex min-w-0 flex-col gap-2">
                <h3 className="text-xl font-semibold tracking-tight text-fg">{item.title}</h3>
                <p className="flex flex-wrap items-center gap-x-3 text-sm text-fg-muted">
                  {item.year && <span>{item.year}</span>}
                  {item.runtime ? <span>{formatRuntime(item.runtime)}</span> : null}
                  <RatingBadge rating={item.rating} />
                </p>
                {item.genres.length > 0 && <p className="text-xs text-fg-subtle">{item.genres.join(' · ')}</p>}
                {item.overview && <p className="line-clamp-5 text-sm text-fg-muted">{item.overview}</p>}
              </div>
            </div>
          ) : null}
          <div className="mt-5 flex flex-wrap justify-end gap-2">
            <Button variant="secondary" icon={<Dices />} loading={pick.isPending} onClick={() => mutate(item?.id)} disabled={nothing}>
              {t('Another one')}
            </Button>
            {item && (
              <>
                <Button
                  variant="secondary"
                  icon={<Info />}
                  onClick={() => {
                    onClose();
                    void navigate(`/library/items/${encodeURIComponent(item.id)}`);
                  }}
                >
                  {t('Details')}
                </Button>
                <Button
                  icon={<Play />}
                  onClick={() => {
                    onClose();
                    void playItem(item.id);
                  }}
                >
                  {t('Play')}
                </Button>
              </>
            )}
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}

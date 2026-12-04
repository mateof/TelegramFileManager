import { useQuery } from '@tanstack/react-query';
import { Button, cn, Dialog, DialogContent, IconButton, Skeleton } from '@tfm/ui';
import { AlertTriangle, ListEnd, ListVideo, Play } from 'lucide-react';
import { useMemo } from 'react';
import { formatTime } from '@/features/player/format';
import { enqueueAudio, playAudio } from '@/features/player/public';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { cueRows, playableFrom, type CueRow } from './cueModel';
import { closeCueSheet, useCueSheet, type CueRequest } from './cueStore';

function fetchSheet(request: CueRequest, signal: AbortSignal) {
  if (request.local) return api.local.cue({ path: request.id }, signal);
  return api.files.cue(request.channelId ?? '', request.id, { collectionId: request.collectionId }, signal);
}

/** A cue sheet as an album: its tracks, play all / from a track, add to the queue. */
export default function CueSheetDialog() {
  const request = useCueSheet((s) => s.request);
  const { data: sheet, error, isLoading } = useQuery({
    queryKey: ['files', 'cue', request?.local ? 'local' : (request?.channelId ?? ''), request?.collectionId ?? '', request?.id ?? ''],
    queryFn: ({ signal }) => fetchSheet(request as CueRequest, signal),
    enabled: !!request,
    staleTime: 60_000
  });
  const rows = useMemo(() => (sheet && request ? cueRows(sheet, request) : []), [sheet, request]);
  const playable = useMemo(() => playableFrom(rows), [rows]);

  if (!request) return null;

  const play = (fromNumber?: number) => {
    const { tracks, index } = playableFrom(rows, fromNumber);
    if (tracks.length === 0) return;
    playAudio(tracks, index);
    closeCueSheet();
  };
  const enqueue = (tracks: CueRow['track'][], position: 'next' | 'end') => {
    const list = tracks.filter((x): x is NonNullable<CueRow['track']> => !!x);
    if (list.length) enqueueAudio(list, position);
  };

  const description = sheet
    ? [sheet.performer, sheet.date, sheet.genre, t('{count} tracks', { count: sheet.tracks.length })].filter(Boolean).join(' · ')
    : request.name;

  return (
    <Dialog open onOpenChange={(open) => !open && closeCueSheet()}>
      <DialogContent
        size="lg"
        title={sheet?.title || request.name}
        description={description}
        footer={
          <>
            <Button
              variant="secondary"
              icon={<ListEnd />}
              disabled={playable.tracks.length === 0}
              onClick={() => {
                enqueue(playable.tracks, 'end');
                closeCueSheet();
              }}
            >
              {t('Add to queue')}
            </Button>
            <Button icon={<Play />} disabled={playable.tracks.length === 0} onClick={() => play()}>
              {t('Play all')}
            </Button>
          </>
        }
      >
        {error ? (
          <div className="flex items-start gap-2 rounded-xl bg-danger-soft px-3 py-2.5 text-sm text-fg">
            <AlertTriangle className="mt-0.5 size-4 shrink-0 text-danger" />
            <span>
              {t('Could not read the cue sheet')}
              <span className="block text-xs text-fg-muted">{errorMessage(error)}</span>
            </span>
          </div>
        ) : null}

        {sheet && sheet.missingFiles.length > 0 && (
          <p className="mb-2 flex items-start gap-2 rounded-xl bg-warning-soft px-3 py-2 text-xs text-fg">
            <AlertTriangle className="mt-0.5 size-3.5 shrink-0 text-warning" />
            <span>{t('Audio files not found next to the cue sheet: {names}', { names: sheet.missingFiles.join(', ') })}</span>
          </p>
        )}

        <ol className="-mx-2 flex flex-col gap-0.5" aria-label={t('Tracks')}>
          {isLoading &&
            Array.from({ length: 6 }, (_, i) => (
              <li key={i} className="px-2 py-1">
                <Skeleton className="h-10 w-full rounded-xl" />
              </li>
            ))}
          {sheet && rows.length === 0 && <li className="px-3 py-6 text-center text-sm text-fg-muted">{t('The cue sheet has no tracks')}</li>}
          {rows.map((row) => {
            const missing = !row.track;
            return (
              <li key={row.number} className="group flex items-center gap-1">
                <button
                  type="button"
                  disabled={missing}
                  onClick={() => play(row.number)}
                  title={missing ? t('Missing file: {name}', { name: row.fileName }) : t('Play from this track')}
                  className={cn(
                    'flex min-w-0 flex-1 items-center gap-3 rounded-xl px-2 py-1.5 text-left transition-colors focus-visible:outline-2 focus-visible:outline-ring',
                    missing ? 'cursor-not-allowed opacity-50' : 'hover:bg-surface-2'
                  )}
                >
                  <span className="w-7 shrink-0 text-right text-xs tabular-nums text-fg-subtle">{row.number}</span>
                  <span className="min-w-0 flex-1">
                    <span className="block truncate text-sm font-medium text-fg">{row.title}</span>
                    <span className="block truncate text-xs text-fg-muted">
                      {missing ? t('Missing file: {name}', { name: row.fileName }) : (row.performer ?? '')}
                    </span>
                  </span>
                  <span className="shrink-0 text-xs tabular-nums text-fg-muted">{row.duration !== undefined ? formatTime(row.duration) : ''}</span>
                </button>
                {!missing && (
                  <span className="flex shrink-0 opacity-0 transition-opacity focus-within:opacity-100 group-hover:opacity-100 max-md:opacity-70">
                    <IconButton label={t('Play next')} size="xs" onClick={() => enqueue([row.track], 'next')}>
                      <ListVideo />
                    </IconButton>
                    <IconButton label={t('Add to queue')} size="xs" onClick={() => enqueue([row.track], 'end')}>
                      <ListEnd />
                    </IconButton>
                  </span>
                )}
              </li>
            );
          })}
        </ol>
      </DialogContent>
    </Dialog>
  );
}

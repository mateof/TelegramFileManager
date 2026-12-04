import { Button, cn, IconButton, Progress } from '@tfm/ui';
import { AlertTriangle, Ban, CheckCircle2, ChevronDown, FileArchive, PackageOpen, X } from 'lucide-react';
import { useState } from 'react';
import { t } from '@/i18n';
import { archivePercent, isActiveArchive, useArchives, type TrackedArchive } from './archiveStore';
import { archiveErrorText, archivePhaseText, archiveResultText, archiveTitle } from './archiveText';
import { cancelArchive, dismissArchive } from './archiveTracker';

function StatusIcon({ op }: { op: TrackedArchive }) {
  const cls = 'mt-0.5 size-4.5 shrink-0';
  const { phase, failedCount, kind } = op.dto;
  if (phase === 'done' && failedCount === 0) return <CheckCircle2 className={cn(cls, 'text-success')} />;
  if (phase === 'done' || phase === 'failed') return <AlertTriangle className={cn(cls, phase === 'failed' ? 'text-danger' : 'text-warning')} />;
  if (phase === 'cancelled') return <Ban className={cn(cls, 'text-warning')} />;
  return kind === 'extract' ? <PackageOpen className={cn(cls, 'text-accent-400')} /> : <FileArchive className={cn(cls, 'text-accent-400')} />;
}

function tone(op: TrackedArchive) {
  const { phase, failedCount } = op.dto;
  if (phase === 'failed') return 'danger' as const;
  if (phase === 'cancelled' || (phase === 'done' && failedCount > 0)) return 'warning' as const;
  if (phase === 'done') return 'success' as const;
  return 'accent' as const;
}

export function ArchiveCard({ op }: { op: TrackedArchive }) {
  const [open, setOpen] = useState(false);
  const { dto } = op;
  const active = isActiveArchive(op);
  const result = archiveResultText(dto);
  const more = dto.failedCount - dto.failed.length;

  return (
    <div
      role="status"
      aria-live="polite"
      data-testid="archive-card"
      data-phase={dto.phase}
      className="pointer-events-auto w-full animate-slide-in-left rounded-xl border border-border-strong/50 bg-surface p-3 shadow-elevated"
    >
      <div className="flex items-start gap-2.5">
        <StatusIcon op={op} />
        <div className="min-w-0 flex-1">
          <p className="truncate text-sm font-medium" title={archiveTitle(dto)}>
            {archiveTitle(dto)}
          </p>
          {dto.automatic && <p className="text-xs text-fg-subtle">{t('After the download')}</p>}
          {active && <p className="text-xs tabular-nums text-fg-muted">{archivePhaseText(dto)}</p>}
          {result && (
            <p className="truncate text-xs text-fg-muted" title={result}>
              {result}
            </p>
          )}
        </div>
        {!active && (
          <IconButton label={t('Close')} size="xs" onClick={() => dismissArchive(op.id)}>
            <X />
          </IconButton>
        )}
      </div>

      <Progress className="mt-2.5" size="xs" value={archivePercent(dto)} tone={tone(op)} aria-label={archiveTitle(dto)} />

      {active && dto.currentItem && (
        <p className="mt-1.5 truncate text-xs text-fg-subtle" title={dto.currentItem}>
          {dto.currentItem}
        </p>
      )}
      {dto.phase === 'failed' && <p className="mt-1.5 text-xs text-danger">{archiveErrorText(dto.errorCode, dto.error)}</p>}

      <div className="mt-2 flex items-center justify-between gap-2">
        {dto.failedCount > 0 ? (
          <button
            type="button"
            className="flex items-center gap-1 text-xs text-warning hover:underline"
            aria-expanded={open}
            onClick={() => setOpen((v) => !v)}
          >
            {t('{count} entries could not be processed', { count: dto.failedCount })}
            <ChevronDown className={cn('size-3.5 transition-transform', open && 'rotate-180')} />
          </button>
        ) : (
          <span />
        )}
        {active && (
          <Button size="xs" variant="secondary" disabled={op.cancelling || dto.cancelRequested} onClick={() => void cancelArchive(op.id)}>
            {op.cancelling || dto.cancelRequested ? t('Cancelling...') : t('Cancel')}
          </Button>
        )}
      </div>

      {open && dto.failedCount > 0 && (
        <ul aria-label={t('Details')} className="mt-2 max-h-40 space-y-1 overflow-y-auto rounded-lg bg-surface-2/60 p-2 text-xs">
          {dto.failed.map((f, i) => (
            <li key={`${f.path}-${i}`} className="min-w-0">
              <span className="block truncate font-medium" title={f.path}>
                {f.path}
              </span>
              {f.reason && (
                <span className="block truncate text-fg-muted" title={f.reason}>
                  {f.reason}
                </span>
              )}
            </li>
          ))}
          {more > 0 && <li className="text-fg-muted">{t('and {count} more', { count: more })}</li>}
        </ul>
      )}
    </div>
  );
}

/** The progress cards of the running and just finished extractions and compressions (lazy chunk). */
export default function ArchiveProgressPanel() {
  const ops = useArchives((s) => s.ops);
  return (
    <div aria-label={t('Archives')} className="flex flex-col gap-2">
      {ops.map((op) => (
        <ArchiveCard key={op.id} op={op} />
      ))}
    </div>
  );
}

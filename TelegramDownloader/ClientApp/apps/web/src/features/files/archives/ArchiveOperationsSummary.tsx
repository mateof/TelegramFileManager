import { Progress } from '@tfm/ui';
import { archivePercent, isActiveArchive, useArchives } from './archiveStore';
import { archiveTitle } from './archiveText';

/** Extractions and compressions in flight, in the transfers popover (store only, no lazy chunk). */
export function ArchiveOperationsSummary() {
  const active = useArchives((s) => s.ops).filter(isActiveArchive);
  if (active.length === 0) return null;
  return (
    <div className="mt-3 flex flex-col gap-2 border-t border-border pt-3">
      {active.map(({ id, dto }) => (
        <div key={id} className="flex flex-col gap-1">
          <span className="truncate text-xs font-medium">{archiveTitle(dto)}</span>
          <Progress size="xs" value={archivePercent(dto)} aria-label={archiveTitle(dto)} />
        </div>
      ))}
    </div>
  );
}

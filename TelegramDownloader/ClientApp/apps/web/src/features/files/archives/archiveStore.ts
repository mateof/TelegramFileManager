import { isFinalArchivePhase, type ApiArchiveOperationDto } from '@tfm/api-client';
import { create } from 'zustand';

/**
 * Extractions and compressions of local files shown by <ArchiveProgressHost/>
 * on every page: the ones started here and the automatic ones the server
 * starts when a download finishes. In the initial bundle: state only (the
 * server calls are in `archiveTracker.ts`).
 */

export interface TrackedArchive {
  /** Server operation id. */
  id: string;
  dto: ApiArchiveOperationDto;
  /** `Date.now()` of the last news (hub or poll). */
  lastUpdate: number;
  cancelling?: boolean;
}

interface ArchiveState {
  ops: TrackedArchive[];
  upsert: (dto: ApiArchiveOperationDto) => void;
  patch: (id: string, patch: Partial<TrackedArchive>) => void;
  remove: (id: string) => void;
}

export const ARCHIVES_FEATURE = 'local.archives';
export const AUTO_EXTRACT_FEATURE = 'transfers.autoExtract';

export const useArchives = create<ArchiveState>()((set) => ({
  ops: [],
  upsert: (dto) =>
    set((s) => {
      const existing = s.ops.find((o) => o.id === dto.id);
      if (!existing) return { ops: [...s.ops, { id: dto.id, dto, lastUpdate: Date.now() }] };
      // A late hub message must not move an operation back
      if (isFinalArchivePhase(existing.dto.phase) && !isFinalArchivePhase(dto.phase)) return s;
      return {
        ops: s.ops.map((o) =>
          o.id === dto.id ? { ...o, dto, lastUpdate: Date.now(), cancelling: o.cancelling && !isFinalArchivePhase(dto.phase) } : o
        )
      };
    }),
  patch: (id, patch) => set((s) => ({ ops: s.ops.map((o) => (o.id === id ? { ...o, ...patch } : o)) })),
  remove: (id) => set((s) => ({ ops: s.ops.filter((o) => o.id !== id) }))
}));

export function isActiveArchive(op: Pick<TrackedArchive, 'dto'>): boolean {
  return !isFinalArchivePhase(op.dto.phase);
}

/** 0-100, or undefined while it is queued or the totals are not known. */
export function archivePercent(dto: ApiArchiveOperationDto): number | undefined {
  if (dto.phase === 'done') return 100;
  if (dto.phase === 'queued' || dto.phase === 'preparing') return undefined;
  if (dto.totalBytes <= 0 && dto.totalFiles <= 0) return isFinalArchivePhase(dto.phase) ? 100 : undefined;
  return dto.progress;
}

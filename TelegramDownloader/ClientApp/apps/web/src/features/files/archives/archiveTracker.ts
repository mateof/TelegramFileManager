import { isApiError, isFinalArchivePhase, type ApiArchiveOperationDto, type CompressRequest, type ExtractArchiveRequest } from '@tfm/api-client';
import { fileManagerQueryKey } from '@tfm/file-manager';
import { api } from '@/lib/api';
import { queryClient } from '@/lib/queryClient';
import { getEventsHub, useRealtime } from '@/lib/realtime';
import { isActiveArchive, useArchives } from './archiveStore';

/**
 * Starts and follows the extractions and compressions. Progress arrives as
 * `ArchiveProgress` on /hubs/events (also for the automatic extractions the
 * server starts after a download); a 1 s poll covers a hub that is down.
 * When one ends, the local file listings are reloaded.
 */

export const POLL_INTERVAL_MS = 1000;
const STALE_WITHOUT_HUB_MS = 900;
const STALE_WITH_HUB_MS = 5000;
/** A successful operation leaves the panel after this long. */
export const AUTO_DISMISS_MS = 8000;

/** File manager provider of the local files (`LOCAL_PROVIDER_ID`; not imported to keep this module small). */
const LOCAL_PROVIDER_ID = 'local';

const finished = new Set<string>();
const dismissTimers = new Map<string, ReturnType<typeof setTimeout>>();

/** Applies a server state (hub, poll, start or cancel answer). */
export function applyArchiveProgress(dto: ApiArchiveOperationDto): void {
  useArchives.getState().upsert(dto);
  if (isFinalArchivePhase(dto.phase)) onFinished(dto);
  else ensurePolling();
}

function onFinished(dto: ApiArchiveOperationDto): void {
  if (finished.has(dto.id)) return;
  finished.add(dto.id);
  void queryClient.invalidateQueries({ queryKey: fileManagerQueryKey(LOCAL_PROVIDER_ID) });
  if (dto.phase === 'done' && dto.failedCount === 0) {
    dismissTimers.set(
      dto.id,
      setTimeout(() => dismissArchive(dto.id), AUTO_DISMISS_MS)
    );
  }
}

export async function startExtract(body: ExtractArchiveRequest): Promise<void> {
  listenToArchiveProgress();
  const { operationId } = await api.archives.extract(body);
  await track(operationId);
}

export async function startCompress(body: CompressRequest): Promise<void> {
  listenToArchiveProgress();
  const { operationId } = await api.archives.compress(body);
  await track(operationId);
}

/** Shows an operation at once (the hub may be slower than the answer). */
async function track(id: string): Promise<void> {
  try {
    applyArchiveProgress(await api.archives.get(id));
  } catch {
    // The hub or the poll will bring it
  }
}

export async function cancelArchive(id: string): Promise<void> {
  const op = useArchives.getState().ops.find((o) => o.id === id);
  if (!op || !isActiveArchive(op) || op.cancelling) return;
  useArchives.getState().patch(id, { cancelling: true });
  try {
    const dto = await api.archives.cancel(id);
    if (dto) applyArchiveProgress(dto);
  } catch (error) {
    if (!(isApiError(error) && error.status === 409)) useArchives.getState().patch(id, { cancelling: false });
  }
  useArchives.getState().patch(id, { lastUpdate: 0 }); // poll right away
}

export function dismissArchive(id: string): void {
  const timer = dismissTimers.get(id);
  if (timer) clearTimeout(timer);
  dismissTimers.delete(id);
  useArchives.getState().remove(id);
}

let hubListening = false;

/**
 * Listens to `ArchiveProgress` for the whole session (called by the host at
 * startup), so automatic extractions show up even when nothing was started here.
 */
export function listenToArchiveProgress(): void {
  if (hubListening) return;
  hubListening = true;
  void getEventsHub()
    .then((hub) => hub.on('ArchiveProgress', (dto) => applyArchiveProgress(dto)))
    .catch(() => {
      hubListening = false;
    });
}

let pollTimer: ReturnType<typeof setInterval> | null = null;
const inFlight = new Set<string>();

function ensurePolling(): void {
  if (pollTimer) return;
  pollTimer = setInterval(() => void pollArchivesOnce(), POLL_INTERVAL_MS);
}

/** One poll round: every running operation without recent news is read from the server. */
export async function pollArchivesOnce(now = Date.now()): Promise<void> {
  const active = useArchives.getState().ops.filter(isActiveArchive);
  if (active.length === 0) {
    if (pollTimer) clearInterval(pollTimer);
    pollTimer = null;
    return;
  }
  const staleAfter = useRealtime.getState().eventsStatus === 'connected' ? STALE_WITH_HUB_MS : STALE_WITHOUT_HUB_MS;
  await Promise.all(
    active
      .filter((o) => now - o.lastUpdate >= staleAfter && !inFlight.has(o.id))
      .map(async (o) => {
        inFlight.add(o.id);
        try {
          applyArchiveProgress(await api.archives.get(o.id));
        } catch (error) {
          // Expired or unknown: it ended long ago
          if (isApiError(error) && error.status === 404) dismissArchive(o.id);
        } finally {
          inFlight.delete(o.id);
        }
      })
  );
}

/** Test helper. */
export function __resetArchiveTracker(): void {
  finished.clear();
  for (const timer of dismissTimers.values()) clearTimeout(timer);
  dismissTimers.clear();
  if (pollTimer) clearInterval(pollTimer);
  pollTimer = null;
  hubListening = false;
  useArchives.setState({ ops: [] });
}

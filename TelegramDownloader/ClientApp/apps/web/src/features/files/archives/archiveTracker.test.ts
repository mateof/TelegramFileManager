import { ApiError, type ApiArchiveOperationDto } from '@tfm/api-client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const hubHandlers: ((dto: ApiArchiveOperationDto) => void)[] = [];

vi.mock('@/lib/api', () => ({
  api: { archives: { extract: vi.fn(), compress: vi.fn(), get: vi.fn(), cancel: vi.fn() } },
  errorMessage: (e: unknown) => (e instanceof Error ? e.message : String(e))
}));

vi.mock('@/lib/realtime', async () => {
  const { create } = await import('zustand');
  return {
    useRealtime: create(() => ({ eventsStatus: 'disconnected' })),
    getEventsHub: vi.fn(async () => ({
      on: (_name: string, handler: (dto: ApiArchiveOperationDto) => void) => {
        hubHandlers.push(handler);
        return () => undefined;
      }
    }))
  };
});

const { api } = await import('@/lib/api');
const { queryClient } = await import('@/lib/queryClient');
const { useArchives, archivePercent } = await import('./archiveStore');
const tracker = await import('./archiveTracker');
const { archiveErrorText, archiveResultText, archiveTitle } = await import('./archiveText');
const { archiveBaseName, isArchiveName } = await import('./archiveNames');

function dto(patch: Partial<ApiArchiveOperationDto> = {}): ApiArchiveOperationDto {
  return {
    id: 'op1',
    kind: 'extract',
    source: 'descargas/Album.rar',
    destination: 'descargas/Album',
    automatic: false,
    phase: 'working',
    totalFiles: 10,
    totalBytes: 1000,
    processedFiles: 2,
    processedBytes: 250,
    progress: 25,
    currentItem: 'cd1/01.flac',
    failedCount: 0,
    failed: [],
    archivesDeleted: false,
    cancelRequested: false,
    startedAt: '2026-12-04T10:00:00Z',
    ...patch
  };
}

const ops = () => useArchives.getState().ops;

beforeEach(() => {
  tracker.__resetArchiveTracker();
  hubHandlers.length = 0;
  vi.mocked(api.archives.get).mockReset();
  vi.mocked(api.archives.extract).mockReset();
  vi.mocked(api.archives.cancel).mockReset();
});

afterEach(() => vi.useRealTimers());

describe('archive tracking', () => {
  it('shows an extraction it started at once', async () => {
    vi.mocked(api.archives.extract).mockResolvedValue({ operationId: 'op1' });
    vi.mocked(api.archives.get).mockResolvedValue(dto({ phase: 'queued' }));
    await tracker.startExtract({ path: 'descargas/Album.rar' });
    expect(api.archives.extract).toHaveBeenCalledWith({ path: 'descargas/Album.rar' });
    expect(ops().map((o) => o.dto.phase)).toEqual(['queued']);
  });

  it('shows the extractions the server starts after a download (hub)', async () => {
    tracker.listenToArchiveProgress();
    await vi.waitFor(() => expect(hubHandlers).toHaveLength(1));
    hubHandlers[0](dto({ id: 'auto', automatic: true }));
    expect(ops().map((o) => o.id)).toEqual(['auto']);
  });

  it('ignores a late progress message after the end', () => {
    tracker.applyArchiveProgress(dto({ phase: 'failed', errorCode: 'corrupt' }));
    tracker.applyArchiveProgress(dto({ phase: 'working' }));
    expect(ops()[0].dto.phase).toBe('failed');
  });

  it('reloads the local file listings when one ends', () => {
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries');
    tracker.applyArchiveProgress(dto({ phase: 'done', progress: 100 }));
    expect(invalidate).toHaveBeenCalled();
    invalidate.mockRestore();
  });

  it('takes a successful one out of the panel after a while, but keeps a failed one', () => {
    vi.useFakeTimers();
    tracker.applyArchiveProgress(dto({ id: 'ok', phase: 'done' }));
    tracker.applyArchiveProgress(dto({ id: 'ko', phase: 'failed', errorCode: 'wrong_password' }));
    vi.advanceTimersByTime(tracker.AUTO_DISMISS_MS + 10);
    expect(ops().map((o) => o.id)).toEqual(['ko']);
  });

  it('polls a running operation when the hub brings no news', async () => {
    tracker.applyArchiveProgress(dto());
    useArchives.getState().patch('op1', { lastUpdate: 0 });
    vi.mocked(api.archives.get).mockResolvedValue(dto({ processedBytes: 900, progress: 90 }));
    await tracker.pollArchivesOnce(Date.now());
    expect(ops()[0].dto.progress).toBe(90);
  });

  it('forgets an operation the server no longer knows', async () => {
    tracker.applyArchiveProgress(dto());
    useArchives.getState().patch('op1', { lastUpdate: 0 });
    vi.mocked(api.archives.get).mockRejectedValue(new ApiError('not_found', 'gone', 404));
    await tracker.pollArchivesOnce(Date.now());
    expect(ops()).toEqual([]);
  });

  it('asks the server to cancel and shows it while it stops', async () => {
    tracker.applyArchiveProgress(dto());
    vi.mocked(api.archives.cancel).mockResolvedValue(dto({ cancelRequested: true }));
    await tracker.cancelArchive('op1');
    expect(api.archives.cancel).toHaveBeenCalledWith('op1');
    expect(ops()[0].dto.cancelRequested).toBe(true);
  });
});

describe('archive texts', () => {
  it('names the operation after the archive or the archive created', () => {
    expect(archiveTitle(dto())).toBe('Extracting Album.rar');
    expect(archiveTitle(dto({ phase: 'done' }))).toBe('Album.rar extracted');
    expect(archiveTitle(dto({ kind: 'compress', source: '3 items', destination: 'fotos/Viaje.zip', phase: 'done' }))).toBe('Viaje.zip created');
  });

  it('says where the files went and whether the archive was deleted', () => {
    expect(archiveResultText(dto({ phase: 'done', archivesDeleted: true }))).toBe('In /descargas/Album (archive deleted)');
  });

  it('explains the failures by their code', () => {
    expect(archiveErrorText('password_required')).toMatch(/password/);
    expect(archiveErrorText(undefined, 'boom')).toBe('boom');
  });

  it('has no percentage while queued', () => {
    expect(archivePercent(dto({ phase: 'queued' }))).toBeUndefined();
    expect(archivePercent(dto())).toBe(25);
  });
});

describe('archive names', () => {
  it.each(['a.zip', 'b.RAR', 'c.7z', 'd.tar.gz', 'e.part2.rar', 'f.7z.003', 'g.r01', 'h.z01'])('%s is an archive', (name) => {
    expect(isArchiveName(name)).toBe(true);
  });

  it.each(['song.mp3', 'notes.txt', 'zip', 'video.mkv'])('%s is not an archive', (name) => {
    expect(isArchiveName(name)).toBe(false);
  });

  it('proposes the folder name of an archive', () => {
    expect(archiveBaseName('Peli.part1.rar')).toBe('Peli');
    expect(archiveBaseName('src.tar.gz')).toBe('src');
    expect(archiveBaseName('a.7z.001')).toBe('a');
    expect(archiveBaseName('Fotos.zip')).toBe('Fotos');
  });
});

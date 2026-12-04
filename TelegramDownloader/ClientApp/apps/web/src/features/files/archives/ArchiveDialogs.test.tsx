import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen } from '@testing-library/react';
import { ApiError } from '@tfm/api-client';
import { TooltipProvider } from '@tfm/ui';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('@/lib/api', () => ({
  api: {
    archives: { entries: vi.fn(), extract: vi.fn(), compress: vi.fn(), info: vi.fn(), get: vi.fn() },
    transfers: { startDownload: vi.fn() },
    system: { capabilities: vi.fn() }
  },
  errorMessage: (e: unknown) => (e instanceof Error ? e.message : String(e))
}));

vi.mock('@/lib/realtime', async () => {
  const { create } = await import('zustand');
  return { useRealtime: create(() => ({ eventsStatus: 'connected' })), getEventsHub: vi.fn(async () => ({ on: () => () => undefined })) };
});

const { api } = await import('@/lib/api');
const { resetServerFeatures } = await import('@/lib/serverFeatures');
const { ExtractDialog } = await import('./ArchiveDialogs');
const { DownloadToServerDialog } = await import('../DownloadToServerDialog');

function wrap(node: ReactNode) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <TooltipProvider>
        <MemoryRouter>{node}</MemoryRouter>
      </TooltipProvider>
    </QueryClientProvider>
  );
}

const listing = {
  format: 'rar',
  volumeCount: 3,
  isEncrypted: false,
  isSolid: false,
  fileCount: 2,
  folderCount: 1,
  totalSize: 2048,
  truncated: false,
  entries: [
    { path: 'cd1', isDirectory: true, size: 0, compressedSize: 0, isEncrypted: false },
    { path: 'cd1/01.flac', isDirectory: false, size: 2048, compressedSize: 1000, isEncrypted: false }
  ]
};

beforeEach(() => {
  vi.mocked(api.archives.entries).mockReset();
  vi.mocked(api.archives.extract).mockReset();
  vi.mocked(api.archives.get).mockReset();
  vi.mocked(api.transfers.startDownload).mockReset();
  resetServerFeatures();
});

describe('<ExtractDialog>', () => {
  it('shows what the archive contains', async () => {
    vi.mocked(api.archives.entries).mockResolvedValue(listing);
    wrap(<ExtractDialog target={{ path: 'dl/Album.part1.rar', name: 'Album.part1.rar' }} onClose={() => undefined} />);
    expect(await screen.findByText('cd1/01.flac')).toBeInTheDocument();
    expect(screen.getByText(/RAR · 2 files · 2(\.0)? KB · 3 volumes/)).toBeInTheDocument();
  });

  it('asks for the password of a protected archive to list it', async () => {
    vi.mocked(api.archives.entries).mockRejectedValue(new ApiError('password_required', 'protected', 400));
    wrap(<ExtractDialog target={{ path: 'dl/secret.7z', name: 'secret.7z' }} onClose={() => undefined} />);
    expect(await screen.findByText('Write the password to see what it contains.')).toBeInTheDocument();
  });

  it('extracts into a folder named after the archive, with the chosen options', async () => {
    vi.mocked(api.archives.entries).mockResolvedValue(listing);
    vi.mocked(api.archives.extract).mockResolvedValue({ operationId: 'op1' });
    vi.mocked(api.archives.get).mockRejectedValue(new Error('later'));
    const onClose = vi.fn();
    wrap(<ExtractDialog target={{ path: 'dl/Album.part1.rar', name: 'Album.part1.rar' }} onClose={onClose} />);
    expect(screen.getByText('The files go to the folder "Album", next to the archive.')).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'pw' } });
    fireEvent.click(screen.getByRole('checkbox', { name: 'Delete the archive when everything is extracted' }));
    fireEvent.click(screen.getByRole('button', { name: 'Extract' }));
    await vi.waitFor(() => expect(onClose).toHaveBeenCalled());
    expect(api.archives.extract).toHaveBeenCalledWith({ path: 'dl/Album.part1.rar', intoFolder: true, overwrite: 'rename', password: 'pw', deleteArchive: true });
  });
});

describe('<DownloadToServerDialog> extract option', () => {
  const request = { channelId: '1', fileIds: ['f1'], label: 'Peli.part1.rar' };

  it('is not offered by servers that cannot extract downloads', async () => {
    vi.mocked(api.system.capabilities).mockResolvedValue({ apiVersion: 1, serverVersion: 'x', features: [] });
    wrap(<DownloadToServerDialog request={request} onClose={() => undefined} />);
    await screen.findByRole('dialog');
    expect(screen.queryByText('Extract the archives when they finish')).toBeNull();
  });

  it('asks the server to extract and delete the archives when they finish', async () => {
    vi.mocked(api.system.capabilities).mockResolvedValue({ apiVersion: 1, serverVersion: 'x', features: ['transfers.autoExtract'] });
    vi.mocked(api.transfers.startDownload).mockResolvedValue({ accepted: 1, skipped: [], taskId: null });
    wrap(<DownloadToServerDialog request={request} onClose={() => undefined} />);
    fireEvent.click(await screen.findByRole('switch', { name: /Extract the archives when they finish/ }));
    fireEvent.click(screen.getByRole('checkbox', { name: 'Delete the archives when everything is extracted' }));
    fireEvent.click(screen.getByRole('button', { name: 'Download' }));
    await vi.waitFor(() => expect(api.transfers.startDownload).toHaveBeenCalled());
    expect(vi.mocked(api.transfers.startDownload).mock.calls[0][0]).toMatchObject({
      extractArchives: true,
      deleteArchivesAfterExtract: true,
      archivePassword: null
    });
  });
});

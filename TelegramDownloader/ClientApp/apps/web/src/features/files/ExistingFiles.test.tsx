import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen } from '@testing-library/react';
import { TooltipProvider } from '@tfm/ui';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('@/lib/api', () => ({
  api: {
    transfers: { startDownload: vi.fn(), previewDownload: vi.fn() },
    files: { existingNames: vi.fn() },
    system: { capabilities: vi.fn() },
    http: { url: (path: string) => path }
  },
  errorMessage: (e: unknown) => (e instanceof Error ? e.message : String(e))
}));

const { api } = await import('@/lib/api');
const { resetServerFeatures } = await import('@/lib/serverFeatures');
const { DownloadToServerDialog } = await import('./DownloadToServerDialog');
const { createChannelProvider } = await import('../channels/lib/channelProvider');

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

function serverHas(...features: string[]) {
  vi.mocked(api.system.capabilities).mockResolvedValue({ apiVersion: 1, serverVersion: 'x', features });
}

const request = { channelId: '1', fileIds: ['a'], label: 'Album' };

beforeEach(() => {
  vi.clearAllMocks();
  resetServerFeatures();
  vi.mocked(api.transfers.startDownload).mockResolvedValue({ accepted: 1, skipped: [], taskId: null });
});

describe('files already in the destination', () => {
  it('tells what is already there and sends the choice', async () => {
    serverHas('transfers.existingFiles');
    vi.mocked(api.transfers.previewDownload).mockResolvedValue({
      files: 40, bytes: 1, newFiles: 28, sameSize: 9, differentSize: 3, partial: 0, downloading: 0, items: [], itemsTruncated: false
    });
    wrap(<DownloadToServerDialog request={request} onClose={() => undefined} />);

    await screen.findByText('12 of 40 files are already in the folder. 9 with the same size, 3 with another size.');
    expect(screen.getByLabelText('Files that already exist').textContent).toContain('Overwrite them');
    fireEvent.click(screen.getByRole('button', { name: 'Download' }));

    await vi.waitFor(() => expect(api.transfers.startDownload).toHaveBeenCalled());
    expect(vi.mocked(api.transfers.startDownload).mock.calls[0][0]).toMatchObject({ existingFiles: 'overwrite', fileIds: ['a'] });
  });

  it('does not offer it on a server that would ignore it', async () => {
    serverHas();
    wrap(<DownloadToServerDialog request={request} onClose={() => undefined} />);
    await screen.findByRole('dialog');
    expect(screen.queryByText('Files that already exist')).toBeNull();
    expect(api.transfers.previewDownload).not.toHaveBeenCalled();

    const provider = createChannelProvider({ channelId: '1', rootName: 'c' });
    expect(await provider.existingNames!('/x', ['a'])).toEqual([]);
    expect(api.files.existingNames).not.toHaveBeenCalled();
  });

  it('asks the channel folder for the names before an upload', async () => {
    serverHas('transfers.existingFiles');
    vi.mocked(api.files.existingNames).mockResolvedValue(['a']);
    const provider = createChannelProvider({ channelId: '1', rootName: 'c' });
    expect(await provider.existingNames!('/x', ['a', 'b'])).toEqual(['a']);
    expect(vi.mocked(api.files.existingNames).mock.calls[0][1]).toMatchObject({ names: ['a', 'b'] });
  });
});

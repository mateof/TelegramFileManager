import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { TooltipProvider } from '@tfm/ui';
import { afterAll, beforeAll, describe, expect, it, vi } from 'vitest';
import { createClipboardStore } from '../core/clipboard';
import { createMemoryProvider } from '../providers/memoryProvider';
import type { FileAction, FileEntry, FileSystemProvider } from '../types';
import { FileManager, type FileManagerProps } from './FileManager';

// jsdom has no layout: give elements a size so the virtualizer renders rows
const sizes = { offsetHeight: 600, offsetWidth: 800, clientWidth: 800, clientHeight: 600 };
const originals = new Map<string, PropertyDescriptor | undefined>();
beforeAll(() => {
  for (const [k, v] of Object.entries(sizes)) {
    originals.set(k, Object.getOwnPropertyDescriptor(HTMLElement.prototype, k));
    Object.defineProperty(HTMLElement.prototype, k, { configurable: true, get: () => v });
  }
});
afterAll(() => {
  for (const [k, d] of originals) {
    if (d) Object.defineProperty(HTMLElement.prototype, k, d);
    else Reflect.deleteProperty(HTMLElement.prototype, k);
  }
});

function renderFm(actions: FileAction[] = [], view: Partial<FileManagerProps> = {}, prepare?: (provider: FileSystemProvider) => void) {
  const provider = createMemoryProvider({
    files: [{ path: '/docs/a.pdf', size: 2048 }, { path: '/song.mp3', size: 4096 }]
  });
  prepare?.(provider);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={client}>
      <TooltipProvider>
        <div style={{ height: 600 }}>
          <FileManager provider={provider} clipboard={createClipboardStore()} actions={actions} confirmDelete={() => true} {...view} />
        </div>
      </TooltipProvider>
    </QueryClientProvider>
  );
  return provider;
}

describe('<FileManager>', () => {
  it.each([
    ['Keep both', [['new.txt', undefined], ['song.mp3', 'rename']]],
    ['Overwrite', [['new.txt', undefined], ['song.mp3', 'overwrite']]],
    ['Skip the existing ones', [['new.txt', undefined]]],
    ['Cancel', []]
  ])('asks before uploading names already in the folder: %s', async (button, expected) => {
    const provider = renderFm([], {}, (p) => {
      p.existingNames = async (_path, names) => names.filter((n) => n === 'song.mp3');
    });
    const upload = vi.spyOn(provider, 'upload');
    await screen.findByText('song.mp3');
    const input = document.querySelector<HTMLInputElement>('input[type=file]')!;
    fireEvent.change(input, { target: { files: [new File(['a'], 'song.mp3'), new File(['b'], 'new.txt')] } });

    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText('1 of 2 files are already in the folder.')).toBeTruthy();
    expect(upload).not.toHaveBeenCalled();
    fireEvent.click(within(dialog).getByRole('button', { name: button }));

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    await waitFor(() => expect(upload.mock.calls.map(([, file, options]) => [file.name, options?.existing])).toEqual(expected));
  });

  it('uploads nothing when it cannot tell what is in the folder', async () => {
    const onError = vi.fn();
    const provider = renderFm([], { onError }, (p) => {
      p.existingNames = () => Promise.reject(new Error('offline'));
    });
    const upload = vi.spyOn(provider, 'upload');
    await screen.findByText('song.mp3');
    fireEvent.change(document.querySelector<HTMLInputElement>('input[type=file]')!, { target: { files: [new File(['a'], 'song.mp3')] } });
    await waitFor(() => expect(onError).toHaveBeenCalledWith(expect.objectContaining({ message: 'offline' }), 'upload'));
    expect(upload).not.toHaveBeenCalled();
  });

  it('shows the app description of an entry (subtitle, facts, badge)', async () => {
    renderFm([], {
      describeEntry: (entry, entries) =>
        entry.name === 'song.mp3' ? { subtitle: `Band – Song (${entries.length})`, meta: ['3:45'], badge: 'CUE' } : undefined
    });
    await screen.findByText('song.mp3');
    expect(screen.getAllByText(/Band – Song \(2\) · 3:45/).length).toBeGreaterThan(0);
    expect(screen.getByText('CUE')).toBeTruthy();
  });

  it('renders the listing, selects files on click and opens folders on a single click', async () => {
    const run = vi.fn();
    renderFm([{ id: 'share', label: 'Share', selection: 'single', placement: ['selection'], run }]);
    const song = await screen.findByText('song.mp3');
    expect(screen.getByText('docs')).toBeTruthy();

    fireEvent.click(song);
    expect(await screen.findByText('1 selected')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Share' }));
    expect(run).toHaveBeenCalledWith([expect.objectContaining({ name: 'song.mp3' })], expect.anything());

    fireEvent.click(screen.getByText('docs'));
    expect(await screen.findByText('a.pdf')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Up one level' }));
    expect(await screen.findByText('song.mp3')).toBeTruthy();
  });

  it('selects folders with Ctrl/Shift+click instead of opening them', async () => {
    renderFm();
    await screen.findByText('song.mp3');
    fireEvent.click(screen.getByText('docs'), { ctrlKey: true });
    expect(await screen.findByText('1 selected')).toBeTruthy();
    expect(screen.queryByText('a.pdf')).toBeNull();
    fireEvent.click(screen.getByText('song.mp3'), { shiftKey: true });
    expect(await screen.findByText('2 selected')).toBeTruthy();
    expect(screen.queryByText('a.pdf')).toBeNull();
  });

  it('runs an action of the item menu without opening the item (touch)', async () => {
    const onOpen = vi.fn();
    const run = vi.fn();
    const provider = createMemoryProvider({ files: [{ path: '/movie.mp4', size: 1 }] });
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <TooltipProvider>
          <FileManager
            provider={provider}
            clipboard={createClipboardStore()}
            onOpen={onOpen}
            actions={[{ id: 'server', label: 'Download to the server', selection: 'any', placement: ['context'], run }]}
          />
        </TooltipProvider>
      </QueryClientProvider>
    );
    await screen.findByText('movie.mp4');
    const more = screen.getAllByRole('button', { name: 'Actions' })[0];
    fireEvent.pointerDown(more, { button: 0, ctrlKey: false, pointerType: 'mouse' });
    const item = await screen.findByRole('menuitem', { name: 'Download to the server' });
    // A tap on the action: the events bubble through React to the item
    fireEvent.pointerDown(item, { pointerType: 'touch' });
    fireEvent.pointerUp(item, { pointerType: 'touch' });
    fireEvent.click(item);
    expect(run).toHaveBeenCalledWith([expect.objectContaining({ name: 'movie.mp4' })], expect.anything());
    expect(onOpen).not.toHaveBeenCalled();
  });

  it('swallows the rest of a double click on a folder', async () => {
    const onOpen = vi.fn();
    const provider = createMemoryProvider({ files: [{ path: '/docs/a.pdf', size: 1 }] });
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <TooltipProvider>
          <FileManager provider={provider} clipboard={createClipboardStore()} onOpen={onOpen} />
        </TooltipProvider>
      </QueryClientProvider>
    );
    fireEvent.click(await screen.findByText('docs'), { detail: 1 });
    const pdf = await screen.findByText('a.pdf');
    // The second click and the dblclick land on the entry now under the pointer
    fireEvent.click(pdf, { detail: 2 });
    fireEvent.doubleClick(pdf, { detail: 2 });
    expect(onOpen).not.toHaveBeenCalled();
    expect(screen.queryByText('1 selected')).toBeNull();
  });

  it('opens the entry of the first click when the list moves under a double click', async () => {
    const onOpen = vi.fn();
    const provider = createMemoryProvider({ files: [{ path: '/docs/a.pdf', size: 1 }, { path: '/song.mp3', size: 1 }] });
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <TooltipProvider>
          <FileManager provider={provider} clipboard={createClipboardStore()} onOpen={onOpen} />
        </TooltipProvider>
      </QueryClientProvider>
    );
    fireEvent.click(await screen.findByText('song.mp3'), { detail: 1 });
    // The selection bar appeared and pushed the rows: the rest of the double click hits "docs"
    fireEvent.click(screen.getByText('docs'), { detail: 2 });
    fireEvent.doubleClick(screen.getByText('docs'), { detail: 2 });
    expect(onOpen).toHaveBeenCalledWith(expect.objectContaining({ name: 'song.mp3' }), expect.anything());
    expect(screen.queryByText('a.pdf')).toBeNull();
  });

  it('keeps double click to open folders when single click is off', async () => {
    renderFm([], { singleClickFolders: false });
    await screen.findByText('song.mp3');
    fireEvent.click(screen.getByText('docs'));
    expect(await screen.findByText('1 selected')).toBeTruthy();
    expect(screen.queryByText('a.pdf')).toBeNull();
    fireEvent.doubleClick(screen.getByText('docs'));
    expect(await screen.findByText('a.pdf')).toBeTruthy();
  });

  it('creates a folder from the toolbar', async () => {
    const provider = renderFm();
    await screen.findByText('song.mp3');
    fireEvent.click(screen.getByRole('button', { name: 'New folder' }));
    fireEvent.change(await screen.findByLabelText('Folder name'), { target: { value: 'Mixes' } });
    fireEvent.click(screen.getByRole('button', { name: 'Create' }));
    expect(await screen.findByText('Mixes')).toBeTruthy();
    expect(provider.snapshot().some((e) => e.path === '/Mixes')).toBe(true);
  });

  it('filters the folder from the search box', async () => {
    renderFm();
    await screen.findByText('song.mp3');
    fireEvent.change(screen.getByLabelText('Search'), { target: { value: 'a.pdf' } });
    await waitFor(() => expect(screen.queryByText('song.mp3')).toBeNull());
    expect(screen.getByText('a.pdf')).toBeTruthy();
  });

  it('shows the details of the entry whose menu asked for them, selected or not, with the size of a folder', async () => {
    const provider = {
      ...createMemoryProvider({ files: [{ path: '/docs/a.pdf', size: 2048 }, { path: '/song.mp3', size: 4096 }] }),
      stat: vi.fn(async (entry: FileEntry) => (entry.kind === 'folder' ? { ...entry, size: 3 * 1024 * 1024, fileCount: 12, folderCount: 2 } : entry))
    };
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <TooltipProvider>
          <FileManager provider={provider} clipboard={createClipboardStore()} />
        </TooltipProvider>
      </QueryClientProvider>
    );
    fireEvent.click(await screen.findByText('song.mp3'));
    await screen.findByText('1 selected');
    // Folders come first: the menu of "docs", while the song is the one selected
    fireEvent.pointerDown(screen.getAllByRole('button', { name: 'Actions' })[0], { button: 0, ctrlKey: false, pointerType: 'mouse' });
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Details' }));
    const panel = await screen.findByRole('complementary', { name: 'Details' });
    expect(within(panel).getByRole('heading', { name: 'docs' })).toBeTruthy();
    expect(await within(panel).findByText(/^3(\.0+)? MB$/)).toBeTruthy();
    expect(within(panel).getByText('12 files, 2 folders')).toBeTruthy();
    // A new selection takes over
    fireEvent.click(screen.getAllByText('song.mp3')[0], { ctrlKey: true });
    await waitFor(() => expect(within(panel).queryByRole('heading', { name: 'docs' })).toBeNull());
  });

  it('selects the whole folder, loading the pages that were left', async () => {
    const files = Array.from({ length: 25 }, (_, i) => ({ path: `/f${String(i).padStart(3, '0')}.mp3`, size: 1 }));
    const provider = createMemoryProvider({ files, capabilities: { paging: true, sortFields: ['name'] } });
    const list = vi.spyOn(provider, 'list');
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <TooltipProvider>
          <FileManager provider={provider} clipboard={createClipboardStore()} pageSize={10} />
        </TooltipProvider>
      </QueryClientProvider>
    );
    fireEvent.click(await screen.findByText('f000.mp3'));
    await screen.findByText('1 selected');
    fireEvent.click(screen.getByText('Select all'));
    expect(await screen.findByText('25 selected')).toBeTruthy();
    expect(list).toHaveBeenCalledTimes(3);
    expect(screen.getByText('Select all').closest('button')).toHaveProperty('disabled', true);
  }, 15_000);
});

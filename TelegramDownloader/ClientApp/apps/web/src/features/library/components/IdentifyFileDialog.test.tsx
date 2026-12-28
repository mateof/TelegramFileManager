import { ApiError, type ApiLibraryFileDto } from '@tfm/api-client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { api } from '@/lib/api';
import { itemsFilters, parseBrowseFilters } from '../libraryModel';
import { browseLinkOf, listFilterOf } from '../lists';
import { IdentifyFileDialog } from './IdentifyFileDialog';

const spiderMan = { provider: 'tmdb', providerId: '557', kind: 'movie', title: 'Spider-Man', originalTitle: null, year: 2002, overview: null, posterUrl: null, imdbId: null };
const ref = { fileId: 'f1', fileName: 'Spider-Man (2002).mkv', folderPath: '/Pelis/Spider-Man/' };

function show() {
  const onClose = vi.fn();
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter>
        <IdentifyFileDialog channelId="100" file={ref} onClose={onClose} />
      </MemoryRouter>
    </QueryClientProvider>
  );
  return onClose;
}

let match: ReturnType<typeof vi.spyOn>;
beforeEach(() => {
  vi.spyOn(api.library, 'searchProviders').mockResolvedValue([spiderMan] as never);
  match = vi.spyOn(api.library, 'matchFile').mockResolvedValue({} as never) as never;
});
afterEach(() => vi.restoreAllMocks());

describe('IdentifyFileDialog', () => {
  it('says which title the file went to and moves it to the right one', async () => {
    vi.spyOn(api.library, 'file').mockResolvedValue({
      channelId: 100, ...ref, status: 'matched', confidence: 1, kind: 'movie', season: null, episode: null,
      parsed: { title: 'Spider-Man', year: 2002, isSeries: false },
      item: { id: 'i9', kind: 'movie', title: 'Spider', year: 2002, posterUrl: null, fileCount: 2 }
    } as unknown as ApiLibraryFileDto);
    const onClose = show();

    const link = await screen.findByRole('link', { name: 'Spider (2002)' });
    expect(link.getAttribute('href')).toBe('/library/items/i9');
    expect(screen.getByText('That movie has 2 files')).toBeTruthy();
    expect((screen.getByRole('textbox', { name: 'Title' }) as HTMLInputElement).value).toBe('Spider-Man');

    fireEvent.click(await screen.findByRole('button', { name: /Spider-Man/ }));
    await waitFor(() => expect(onClose).toHaveBeenCalled());
    expect(match.mock.calls[0]).toEqual([100, 'f1', { provider: 'tmdb', providerId: '557', kind: 'movie', season: null, episode: null }]);
  });

  it('also assigns a file the library does not have', async () => {
    vi.spyOn(api.library, 'file').mockRejectedValue(new ApiError('file_not_found', 'File not found in the library', 404));
    show();
    expect(await screen.findByText(/The library does not have this file/)).toBeTruthy();
    fireEvent.click(await screen.findByRole('button', { name: /Spider-Man/ }));
    await waitFor(() => expect(match).toHaveBeenCalled());
    expect(match.mock.calls[0].slice(0, 2)).toEqual([100, 'f1']);
  });
});

describe('repeated files filter', () => {
  it('goes from the URL to the query and to a smart list and back', () => {
    const filters = parseBrowseFilters(new URLSearchParams('duplicates=1'), 'movie');
    expect(itemsFilters(filters).duplicates).toBe(true);
    expect(itemsFilters(parseBrowseFilters(new URLSearchParams(), 'movie')).duplicates).toBeUndefined();
    expect(browseLinkOf(listFilterOf(filters), 'l1')).toContain('duplicates=1');
  });
});

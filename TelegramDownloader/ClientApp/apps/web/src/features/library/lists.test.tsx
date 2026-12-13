import type { ApiLibraryItemDetailDto } from '@tfm/api-client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ConfirmHost } from '@tfm/ui';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ReactNode } from 'react';
import { createMemoryRouter, MemoryRouter, RouterProvider } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { WatchlistButton } from './components/ListControls';
import { browseLinkOf, listFilterOf } from './lists';
import { parseBrowseFilters } from './libraryModel';
import LibraryListPage from './pages/LibraryListPage';

function envelope(data: unknown, status = 200) {
  return new Response(JSON.stringify({ success: status < 400, data, error: status < 400 ? null : { code: 'x', message: 'x' } }), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

const item = (id: string) => ({ id, title: id, kind: 'movie', genres: [], watch: { completed: false, inProgress: false, progress: 0, episodesWatched: 0, episodesTotal: 0 } });

interface Call {
  path: string;
  method: string;
  body: unknown;
}

function mockServer() {
  const calls: Call[] = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url;
    const path = url.replace(/^https?:\/\/[^/]+/, '').split('?')[0]!;
    const method = init?.method ?? 'GET';
    calls.push({ path, method, body: init?.body ? JSON.parse(String(init.body)) : null });
    if (path === '/api/v1/library/lists/l1' && method === 'GET')
      return envelope({ id: 'l1', name: 'Finde', kind: 'manual', isWatchlist: false, removeWatched: false, count: 2, posters: [], items: [item('dune'), item('up')], updatedAt: '' });
    if (path.startsWith('/api/v1/library/lists')) return envelope(null);
    return envelope(null, 404);
  });
  return calls;
}

function wrap(node: ReactNode) {
  return <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>{node}<ConfirmHost /></QueryClientProvider>;
}

afterEach(() => vi.restoreAllMocks());

describe('lists', { timeout: 30_000 }, () => {
  it('keeps the filters of the browse page in a smart list and back', () => {
    const filters = parseBrowseFilters(new URLSearchParams('genre=Drama&decade=1990&rating=7&watch=unwatched&sort=rating'), 'movie');
    const saved = listFilterOf(filters);
    expect(saved).toMatchObject({ kind: 'movie', genre: 'Drama', minYear: 1990, maxYear: 1999, minRating: 7, watch: 'unwatched', sortBy: 'rating', sortDescending: true });
    const link = browseLinkOf(saved, 'l9');
    expect(link.startsWith('/library/movies?')).toBe(true);
    const back = parseBrowseFilters(new URLSearchParams(link.split('?')[1]), 'movie');
    expect(listFilterOf(back)).toEqual(saved);
  });

  it('puts a title in "My list" and takes it out', async () => {
    const calls = mockServer();
    const user = userEvent.setup();
    const detail = { ...item('dune'), inLists: [], inWatchlist: false } as unknown as ApiLibraryItemDetailDto;
    const { rerender } = render(wrap(<MemoryRouter><WatchlistButton item={detail} /></MemoryRouter>));
    await user.click(screen.getByRole('button', { name: 'My list' }));
    await waitFor(() => expect(calls.some((c) => c.method === 'PUT' && c.path === '/api/v1/library/lists/watchlist/items/dune')).toBe(true));

    rerender(wrap(<MemoryRouter><WatchlistButton item={{ ...detail, inWatchlist: true }} /></MemoryRouter>));
    await user.click(screen.getByRole('button', { name: 'In my list' }));
    await waitFor(() => expect(calls.some((c) => c.method === 'DELETE' && c.path === '/api/v1/library/lists/watchlist/items/dune')).toBe(true));
  });

  it('orders and empties a list by hand', async () => {
    const calls = mockServer();
    const user = userEvent.setup();
    const router = createMemoryRouter([{ path: '/library/lists/:id', element: <LibraryListPage /> }], { initialEntries: ['/library/lists/l1'] });
    render(wrap(<RouterProvider router={router} />));
    const after = await screen.findAllByRole('button', { name: 'Move after' });
    expect(screen.getAllByRole('button', { name: 'Move before' })[0]).toBeDisabled();
    await user.click(after[0]!);
    await waitFor(() => expect(calls.find((c) => c.method === 'PUT' && c.path === '/api/v1/library/lists/l1/order')?.body).toEqual({ ids: ['up', 'dune'] }));
    await user.click(screen.getByRole('button', { name: 'Take up out of the list' }));
    await waitFor(() => expect(calls.some((c) => c.method === 'DELETE' && c.path === '/api/v1/library/lists/l1/items/up')).toBe(true));
  });
});

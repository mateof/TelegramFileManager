import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { PosterCard } from './components/Cards';
import LibraryItemPage from './pages/LibraryItemPage';

const watch = { completed: false, inProgress: false, progress: 0, episodesWatched: 0, episodesTotal: 0 };
const dune = { id: 'dune', title: 'Dune', kind: 'movie', genres: [], watch, seasonCount: 0, fileCount: 1, files: [], seasons: [], cast: [], recommendations: [] };

function setup(from: string) {
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url;
    const found = url.includes('/library/items/dune');
    return new Response(JSON.stringify({ success: found, data: found ? dune : null, error: found ? null : { code: 'x', message: 'x' } }), {
      status: found ? 200 : 404,
      headers: { 'Content-Type': 'application/json' }
    });
  });
  const card = <PosterCard item={dune as never} />;
  const router = createMemoryRouter(
    [
      { path: '/library', element: card },
      { path: '/library/:section', element: card },
      { path: '/library/items/:id', element: <LibraryItemPage /> }
    ],
    { initialEntries: [from] }
  );
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <RouterProvider router={router} />
    </QueryClientProvider>
  );
  return router;
}

afterEach(() => vi.restoreAllMocks());

describe('the link back of a title', () => {
  it.each([
    ['/library/movies?genre=Drama&sort=title', 'Movies'],
    ['/library/documentaries', 'Documentaries'],
    ['/library/all?q=du', 'All titles']
  ])('goes back in the history to %s', async (from, label) => {
    const router = setup(from);
    const listKey = router.state.location.key;
    await userEvent.click(screen.getByRole('link', { name: /Dune/ }));
    const back = await screen.findByRole('link', { name: label });
    expect(back).toHaveAttribute('href', from);
    await userEvent.click(back);
    expect(router.state.location.pathname + router.state.location.search).toBe(from);
    expect(router.state.location.key).toBe(listKey);
  });

  it('opens the section of the title when it was not opened from a section', async () => {
    const router = setup('/library');
    await userEvent.click(screen.getByRole('link', { name: /Dune/ }));
    await userEvent.click(await screen.findByRole('link', { name: 'Movies' }));
    expect(router.state.location.pathname).toBe('/library/movies');
    expect(router.state.historyAction).toBe('PUSH');
  });
});

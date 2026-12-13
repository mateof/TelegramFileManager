import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import LibrarySagasPage from './pages/LibrarySagasPage';

afterEach(() => vi.restoreAllMocks());

describe('sagas', { timeout: 30_000 }, () => {
  it('lists the sagas of the library with their movies', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(async () =>
      new Response(
        JSON.stringify({
          success: true,
          data: [{ id: '2150', name: 'Shrek', posterUrl: null, owned: 2, watched: 1, firstYear: 2001, lastYear: 2004 }],
          error: null
        }),
        { status: 200, headers: { 'Content-Type': 'application/json' } }
      )
    );
    render(
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter>
          <LibrarySagasPage />
        </MemoryRouter>
      </QueryClientProvider>
    );
    const link = await screen.findByRole('link', { name: /Shrek/ });
    expect(link).toHaveAttribute('href', '/library/collections/2150');
    expect(screen.getByText('2 movies')).toBeInTheDocument();
    expect(screen.getByText('2001–2004 · 1 of 2 watched')).toBeInTheDocument();
  });
});

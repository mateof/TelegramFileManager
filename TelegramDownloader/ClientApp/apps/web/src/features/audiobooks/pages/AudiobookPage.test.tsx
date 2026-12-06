import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen } from '@testing-library/react';
import { TooltipProvider } from '@tfm/ui';
import { MemoryRouter, Route, Routes } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('@/lib/api', () => ({
  api: { audiobooks: { get: vi.fn() } },
  errorMessage: (e: unknown) => (e instanceof Error ? e.message : String(e))
}));
vi.mock('@/features/player/public', async () => ({
  ...(await vi.importActual<object>('@/features/player/book')),
  playBook: vi.fn()
}));

const { api } = await import('@/lib/api');
const { playBook } = await import('@/features/player/public');
const { default: AudiobookPage } = await import('./AudiobookPage');

const detail = {
  id: 'b1',
  title: 'El imperio final',
  subtitle: null,
  authors: ['Brandon Sanderson'],
  narrators: ['Narrador'],
  series: [{ name: 'Nacidos de la bruma', sequence: '1' }],
  year: 2006,
  language: 'es',
  coverUrl: null,
  durationMs: 200_000,
  size: 1,
  trackCount: 2,
  chapterCount: 2,
  status: 'matched',
  confidence: 1,
  locked: false,
  provider: 'itunes',
  channelId: 5,
  folderPath: '/Audiolibros/El imperio final/',
  createdAt: '',
  progress: { positionMs: 130_000, durationMs: 200_000, progress: 0.65, finished: false, finishedAt: null, speed: 1.5, startedAt: '', lastPlayedAt: '' },
  description: 'Sinopsis.',
  publisher: null,
  genres: [],
  rating: null,
  providerId: '1',
  externalIds: {},
  matchSource: 'auto',
  chapterSource: 'files',
  error: null,
  parsed: { title: 'El imperio final', author: null, narrator: null, series: null, sequence: null, year: null },
  tracks: [
    { index: 0, fileId: 'f1', fileName: '01.mp3', title: null, size: 1, durationMs: 100_000, startMs: 0, isSplit: false, messageId: 1, contentUrl: 'c1', playbackUrl: 'p1' },
    { index: 1, fileId: 'f2', fileName: '02.mp3', title: null, size: 1, durationMs: 100_000, startMs: 100_000, isSplit: false, messageId: 2, contentUrl: 'c2', playbackUrl: 'p2' }
  ],
  chapters: [
    { index: 0, title: 'Prólogo', startMs: 0, endMs: 100_000 },
    { index: 1, title: 'La huida', startMs: 100_000, endMs: 200_000 }
  ],
  bookmarks: [{ id: 'm1', positionMs: 42_000, note: 'Una frase', createdAt: '' }]
};

function renderPage() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <TooltipProvider>
        <MemoryRouter initialEntries={['/audiobooks/b1']}>
          <Routes>
            <Route path="/audiobooks/:id" element={<AudiobookPage />} />
          </Routes>
        </MemoryRouter>
      </TooltipProvider>
    </QueryClientProvider>
  );
}

beforeEach(() => {
  vi.mocked(api.audiobooks.get).mockResolvedValue(detail as never);
  vi.mocked(playBook).mockReset();
});

describe('<AudiobookPage>', () => {
  it('shows the book, its chapters and bookmarks', async () => {
    renderPage();
    expect(await screen.findByRole('heading', { name: 'El imperio final' })).toBeInTheDocument();
    expect(screen.getByText('Narrated by Narrador')).toBeInTheDocument();
    expect(screen.getByText('Nacidos de la bruma, book 1')).toBeInTheDocument();
    expect(screen.getByText('La huida')).toBeInTheDocument();
    expect(screen.getByText('Una frase')).toBeInTheDocument();
  });

  it('continues where it was left, at the book speed', async () => {
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: /Continue · 2:10/ }));
    const [book, tracks, position, speed] = vi.mocked(playBook).mock.calls[0];
    expect(book.trackStarts).toEqual([0, 100_000]);
    expect(tracks.map((t) => t.url)).toEqual(['p1', 'p2']);
    expect(speed).toBe(1.5);
    expect(position).toBe(130_000);
  });

  it('plays a chapter from its start', async () => {
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: /La huida/ }));
    expect(vi.mocked(playBook).mock.calls[0][2]).toBe(100_000);
  });
});

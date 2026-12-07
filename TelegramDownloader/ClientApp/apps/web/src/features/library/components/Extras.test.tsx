import type { ApiLibraryCreditDto, ApiLibraryVideoDto } from '@tfm/api-client';
import { fireEvent, render, screen, within } from '@testing-library/react';
import type { ReactElement } from 'react';
import { MemoryRouter } from 'react-router';
import { describe, expect, it, vi } from 'vitest';
import { CastRow, CollectionCard, CrewLine, TrailerDialog } from './Extras';

const credit = (personId: string, name: string, role: string, extra: Partial<ApiLibraryCreditDto> = {}): ApiLibraryCreditDto => ({
  personId,
  name,
  role,
  character: null,
  job: null,
  profileUrl: null,
  episodeCount: null,
  ...extra
});

const video = (key: string, extra: Partial<ApiLibraryVideoDto> = {}): ApiLibraryVideoDto => ({
  key,
  site: 'YouTube',
  name: `Video ${key}`,
  type: 'Trailer',
  language: 'es',
  country: 'ES',
  official: true,
  publishedAt: null,
  watchUrl: `https://www.youtube.com/watch?v=${key}`,
  embedUrl: `https://www.youtube-nocookie.com/embed/${key}`,
  ...extra
});

const inRouter = (ui: ReactElement) => render(<MemoryRouter>{ui}</MemoryRouter>);

describe('library extras', () => {
  it('links every actor to their page, with the character they play', () => {
    inRouter(<CastRow cast={[credit('1', 'Keanu Reeves', 'actor', { character: 'Neo' }), credit('2', 'Bryan Cranston', 'actor', { character: 'Walter White', episodeCount: 62 })]} />);
    const keanu = screen.getByRole('link', { name: /Keanu Reeves/ });
    expect(keanu).toHaveAttribute('href', '/library/people/1');
    expect(within(keanu).getByText('Neo')).toBeInTheDocument();
    expect(screen.getByText('Walter White · 62 episodes')).toBeInTheDocument();
  });

  it('shows nothing without cast', () => {
    const { container } = inRouter(<CastRow cast={[]} />);
    expect(container).toBeEmptyDOMElement();
  });

  it('groups the crew by role, each name a link', () => {
    inRouter(
      <CrewLine
        crew={[
          credit('9', 'Lana Wachowski', 'director'),
          credit('10', 'Lilly Wachowski', 'director'),
          credit('9', 'Lana Wachowski', 'writer', { job: 'Writer' })
        ]}
      />
    );
    expect(screen.getByText('Directors')).toBeInTheDocument();
    expect(screen.getByText('Writer')).toBeInTheDocument();
    expect(screen.getAllByRole('link', { name: 'Lana Wachowski' })).toHaveLength(2);
    expect(screen.getByRole('link', { name: 'Lilly Wachowski' })).toHaveAttribute('href', '/library/people/10');
  });

  it('links a movie to its saga with how many of its movies the library has', () => {
    inRouter(<CollectionCard collection={{ id: '2344', name: 'Matrix: Colección', posterUrl: null, backdropUrl: null, owned: 2 }} />);
    expect(screen.getByRole('link', { name: /Matrix: Colección/ })).toHaveAttribute('href', '/library/collections/2344');
    expect(screen.getByText('You have 2 movies of it')).toBeInTheDocument();
  });

  it('embeds the trailer without cookies and switches between trailers', () => {
    render(<TrailerDialog title="Matrix" trailers={[video('a'), video('b', { type: 'Teaser' })]} open onClose={vi.fn()} />);
    const frame = () => document.querySelector('iframe')!;
    expect(frame().src).toMatch(/^https:\/\/www\.youtube-nocookie\.com\/embed\/a\?autoplay=1/);
    expect(screen.getByRole('link', { name: /Open in YouTube/ })).toHaveAttribute('href', 'https://www.youtube.com/watch?v=a');
    fireEvent.click(screen.getByRole('button', { name: 'Teaser 2' }));
    expect(frame().src).toContain('/embed/b?');
  });

  it('renders nothing without trailers', () => {
    render(<TrailerDialog title="Matrix" trailers={[]} open onClose={vi.fn()} />);
    expect(document.querySelector('iframe')).toBeNull();
  });
});

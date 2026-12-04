import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { ViewerItem } from '../../public';
import TextDocumentView from './TextDocumentView';

/** A server holding `text` that honours `Range: bytes=a-b`. */
function serve(text: string) {
  const content = new TextEncoder().encode(text);
  const fetchMock = vi.fn(async (_url: string, init?: RequestInit) => {
    const [, a, b] = /bytes=(\d+)-(\d+)/.exec(new Headers(init?.headers).get('Range') ?? '') ?? [];
    const start = Number(a ?? 0);
    const end = Math.min(Number(b ?? content.length - 1), content.length - 1);
    return new Response(content.slice(start, end + 1), { status: 206, headers: { 'Content-Range': `bytes ${start}-${end}/${content.length}` } });
  });
  vi.stubGlobal('fetch', fetchMock);
  return fetchMock;
}

function show(item: Partial<ViewerItem>, format: Parameters<typeof TextDocumentView>[0]['format']) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const full = { id: '1', kind: 'text', url: '/content/1', ...item } as ViewerItem;
  render(
    <QueryClientProvider client={client}>
      <TextDocumentView item={full} format={format} />
    </QueryClientProvider>
  );
}

afterEach(() => vi.unstubAllGlobals());

describe('TextDocumentView', () => {
  it('opens a big log at its end and can go to its start', async () => {
    const lines = Array.from({ length: 200_000 }, (_, i) => `line ${i}`).join('\n');
    serve(lines);
    show({ name: 'server.log', size: new TextEncoder().encode(lines).length }, 'text');

    expect(await screen.findByText(/line 199999$/)).toBeInTheDocument();
    expect(screen.getByText(/^Showing the last 2(.0)? MB of/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /Start/ }));
    expect(await screen.findByText(/^line 0 line 1 /)).toBeInTheDocument();
    expect(screen.getByText(/^Showing the first 2(.0)? MB of/)).toBeInTheDocument();
  });

  it('shows a small file whole, without the start/end switch', async () => {
    serve('hello\nworld');
    show({ name: 'notes.txt' }, 'text');
    expect(await screen.findByText('hello world', { normalizer: (s) => s.replace(/\s+/g, ' ') })).toBeInTheDocument();
    expect(screen.queryByRole('group', { name: 'Part of the file' })).toBeNull();
  });

  it('renders Markdown and shows its source on demand', async () => {
    serve('# Title\n\nSome **bold** text and a [link](https://example.com).');
    show({ name: 'README.md' }, 'markdown');

    expect(await screen.findByRole('heading', { name: 'Title' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'link' })).toHaveAttribute('target', '_blank');

    fireEvent.click(screen.getByRole('button', { name: 'Source' }));
    expect(await screen.findByText(/^# Title/)).toBeInTheDocument();
  });

  it('does not render raw HTML of a Markdown file', async () => {
    serve('Hi <img src=x onerror="alert(1)"> <script>alert(2)</script>');
    show({ name: 'evil.md' }, 'markdown');
    await screen.findByText(/^Hi/);
    expect(document.querySelector('img[onerror]')).toBeNull();
    expect(document.querySelector('script')).toBeNull();
  });

  it('shows a CSV as a table with its first row as the header', async () => {
    serve('Nombre;Ciudad\nAna;Vigo\nLuis;Lugo\n');
    show({ name: 'people.csv' }, 'csv');
    expect(await screen.findByRole('columnheader', { name: 'Ciudad' })).toBeInTheDocument();
    expect(screen.getByRole('table')).toBeInTheDocument();
  });
});

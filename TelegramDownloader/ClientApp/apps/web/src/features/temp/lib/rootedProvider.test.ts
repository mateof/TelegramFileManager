import type { FileEntry, FileSystemProvider } from '@tfm/file-manager';
import { describe, expect, it, vi } from 'vitest';
import { addRoot, createRootedProvider, stripRoot } from './rootedProvider';

const entry = (path: string, parentPath: string, id = path.slice(1)): FileEntry => ({ id, name: path.split('/').pop()!, kind: 'file', path, parentPath });

function inner(): FileSystemProvider & { calls: unknown[][] } {
  const calls: unknown[][] = [];
  return {
    calls,
    id: 'local',
    rootName: 'Local',
    capabilities: { rename: true, move: true, copy: true, delete: true, createFolder: true, upload: true, download: true, search: false, preview: true, thumbnails: true, paging: true, sortFields: ['name'], serverFilter: true },
    list: vi.fn(async (path: string) => {
      calls.push(['list', path]);
      return { items: [entry('/temp/_temp/a.mp3', '/temp/_temp')], page: 1, pageSize: 50, totalItems: 1, hasNext: false };
    }),
    move: vi.fn(async (entries: FileEntry[], target: string) => {
      calls.push(['move', entries.map((e) => e.path), target]);
    }),
    upload: vi.fn(async (target: string) => {
      calls.push(['upload', target]);
    })
  };
}

describe('rooted provider', () => {
  it('maps paths in and out of the root', () => {
    expect(stripRoot('/temp', '/temp')).toBe('/');
    expect(stripRoot('/temp', '/temp/_temp/x')).toBe('/_temp/x');
    expect(stripRoot('/temp', '/temporal/x')).toBe('/temporal/x');
    expect(addRoot('/temp', '/')).toBe('/temp');
    expect(addRoot('/temp', '/_temp')).toBe('/temp/_temp');
  });

  it('lists the inner folder and shows it from its own root, keeping the ids', async () => {
    const base = inner();
    const p = createRootedProvider(base, '/temp', 'local-temp', 'Temp');
    const page = await p.list('/_temp');
    expect(base.calls[0]).toEqual(['list', '/temp/_temp']);
    expect(page.items[0]).toMatchObject({ path: '/_temp/a.mp3', parentPath: '/_temp', id: 'temp/_temp/a.mp3' });
    expect(p.id).toBe('local-temp');
  });

  it('sends the operations with the inner paths', async () => {
    const base = inner();
    const p = createRootedProvider(base, '/temp', 'local-temp', 'Temp');
    await p.move!([entry('/_temp/a.mp3', '/_temp', 'temp/_temp/a.mp3')], '/Strm');
    await p.upload!('/', new File([], 'x'), {});
    expect(base.calls).toEqual([
      ['move', ['/temp/_temp/a.mp3'], '/temp/Strm'],
      ['upload', '/temp']
    ]);
    expect(p.copy).toBeUndefined();
  });
});

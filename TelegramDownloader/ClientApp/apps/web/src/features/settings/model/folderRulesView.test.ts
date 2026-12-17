import type { LibraryFolderRule } from '@tfm/api-client';
import { describe, expect, it } from 'vitest';
import { defaultFolderRulesView, viewFolderRules, type FolderRulesView } from './folderRulesView';

const rules: LibraryFolderRule[] = [
  { channelId: 2, path: '/Series/', kind: 'series', title: 'Cosmos' },
  { channelId: 1, path: '/Películas/', kind: 'movie' },
  { channelId: 1, path: '/', topicId: 7, kind: 'documentary' },
  { channelId: 2, path: '/Extras/', kind: 'ignore' },
  { channelId: 1, path: '/Audiolibros/', kind: 'audiobook' }
];
const names = {
  channel: (id: number) => (id === 1 ? 'Cine' : 'Archivo'),
  topic: (r: LibraryFolderRule) => (r.topicId === 7 ? 'Naturaleza' : undefined),
  kind: (k: string) => ({ series: 'Series', movie: 'Películas', documentary: 'Documentales', ignore: 'Ignorar', audiobook: 'Audiolibros' })[k] ?? k
};
const view = (patch: Partial<FolderRulesView>) => viewFolderRules(rules, { ...defaultFolderRulesView, ...patch }, names);
const places = (rs: LibraryFolderRule[]) => rs.map((r) => (r.topicId ? `#${r.topicId}` : r.path));

describe('viewFolderRules', () => {
  it('orders by channel name, then by topic and folder', () => {
    expect(places(view({}).rows)).toEqual(['/Extras/', '/Series/', '/Audiolibros/', '/Películas/', '#7']);
    expect(places(view({ desc: true }).rows)[0]).toBe('#7');
  });

  it('orders by kind name', () => {
    expect(view({ sort: 'kind' }).rows.map((r) => r.kind)).toEqual(['audiobook', 'documentary', 'ignore', 'movie', 'series']);
  });

  it('searches the channel, the folder, the topic, the title and the kind, without accents', () => {
    expect(places(view({ search: 'peliculas' }).matching)).toEqual(['/Películas/']);
    expect(places(view({ search: 'naturaleza' }).matching)).toEqual(['#7']);
    expect(places(view({ search: 'cosmos' }).matching)).toEqual(['/Series/']);
    expect(view({ search: 'archivo' }).matching).toHaveLength(2);
    expect(places(view({ search: 'documentales' }).matching)).toEqual(['#7']);
  });

  it('filters by channel and by kind', () => {
    expect(view({ channelId: 2 }).matching.every((r) => r.channelId === 2)).toBe(true);
    expect(places(view({ channelId: 1, kind: 'movie' }).matching)).toEqual(['/Películas/']);
  });

  it('pages, keeping the page within the pages there are', () => {
    const second = view({ pageSize: 2, page: 2 });
    expect(second.pages).toBe(3);
    expect(places(second.rows)).toEqual(['/Audiolibros/', '/Películas/']);
    expect(view({ pageSize: 2, page: 9 }).page).toBe(3);
    expect(view({ search: 'nada' })).toMatchObject({ rows: [], page: 1, pages: 1 });
  });
});

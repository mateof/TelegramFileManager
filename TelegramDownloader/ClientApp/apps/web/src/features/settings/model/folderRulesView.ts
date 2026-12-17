import type { LibraryFolderRule } from '@tfm/api-client';

export type FolderRuleSort = 'channel' | 'folder' | 'kind';

/** What the list of folder rules shows: a search, two filters, an order and a page. */
export interface FolderRulesView {
  search: string;
  /** A channel id, or null for every channel. */
  channelId: number | null;
  /** A rule kind, or null for every kind. */
  kind: string | null;
  sort: FolderRuleSort;
  desc: boolean;
  /** 1-based. */
  page: number;
  pageSize: number;
}

export const FOLDER_RULE_PAGE_SIZES = [10, 25, 50, 100] as const;

export const defaultFolderRulesView: FolderRulesView = { search: '', channelId: null, kind: null, sort: 'channel', desc: false, page: 1, pageSize: 10 };

export interface FolderRulesPage {
  /** The rules that pass the search and the filters, in order (every page). */
  matching: LibraryFolderRule[];
  /** The rules of the page shown. */
  rows: LibraryFolderRule[];
  /** The page shown: the one asked for, within the pages there are. */
  page: number;
  pages: number;
}

const fold = (s: string) =>
  s
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .toLowerCase();

/**
 * The rules the list shows. The search looks at the channel name, the folder,
 * the topic name and the title of the series; `names` gives the channel and the
 * topic names, `kindName` the name of a kind (so "serie" finds the series).
 */
export function viewFolderRules(
  rules: readonly LibraryFolderRule[],
  view: FolderRulesView,
  names: { channel: (id: number) => string; topic?: (rule: LibraryFolderRule) => string | undefined; kind?: (kind: string) => string }
): FolderRulesPage {
  const q = fold(view.search.trim());
  const text = (r: LibraryFolderRule) =>
    fold([names.channel(r.channelId), r.path, names.topic?.(r) ?? '', r.title ?? '', names.kind?.(r.kind) ?? r.kind].join(' '));
  const place = (r: LibraryFolderRule) => (r.topicId ? `${names.topic?.(r) ?? ''}#${r.topicId}` : r.path);
  const byChannel = (a: LibraryFolderRule, b: LibraryFolderRule) => names.channel(a.channelId).localeCompare(names.channel(b.channelId));
  const byPlace = (a: LibraryFolderRule, b: LibraryFolderRule) => (a.topicId ?? 0) - (b.topicId ?? 0) || place(a).localeCompare(place(b));
  const byKind = (a: LibraryFolderRule, b: LibraryFolderRule) => (names.kind?.(a.kind) ?? a.kind).localeCompare(names.kind?.(b.kind) ?? b.kind);
  const order = {
    channel: [byChannel, byPlace],
    folder: [byPlace, byChannel],
    kind: [byKind, byChannel, byPlace]
  }[view.sort];

  const matching = rules
    .filter((r) => (view.channelId === null || r.channelId === view.channelId) && (view.kind === null || r.kind === view.kind) && (!q || text(r).includes(q)))
    .sort((a, b) => {
      for (const compare of order) {
        const c = compare(a, b);
        if (c !== 0) return view.desc ? -c : c;
      }
      return 0;
    });
  const pages = Math.max(1, Math.ceil(matching.length / view.pageSize));
  const page = Math.min(Math.max(1, view.page), pages);
  return { matching, rows: matching.slice((page - 1) * view.pageSize, page * view.pageSize), page, pages };
}

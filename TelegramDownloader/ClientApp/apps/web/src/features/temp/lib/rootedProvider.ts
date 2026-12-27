import { joinPath, normalizePath, type FileEntry, type FileSystemProvider } from '@tfm/file-manager';

/** `/temp/a/b` → `/a/b` (relative to `root`); paths outside of it stay as they are. */
export function stripRoot(root: string, path: string): string {
  const p = normalizePath(path);
  if (p === root) return '/';
  return p.startsWith(`${root}/`) ? p.slice(root.length) : p;
}

/** `/a/b` → `/temp/a/b`. */
export function addRoot(root: string, path: string): string {
  const p = normalizePath(path);
  return p === '/' ? root : joinPath(root, p.slice(1));
}

/**
 * A provider limited to one folder of another: it shows `root` as its own
 * root. Entry ids (what the API calls use) are not changed; only the paths
 * the file manager shows and navigates are.
 */
export function createRootedProvider(inner: FileSystemProvider, root: string, id: string, rootName: string): FileSystemProvider {
  const base = normalizePath(root);
  const rebase = (e: FileEntry): FileEntry => ({ ...e, path: stripRoot(base, e.path), parentPath: stripRoot(base, e.parentPath) });
  const maybe = (e: FileEntry | void) => (e ? rebase(e) : undefined);
  const outside = (e: FileEntry): FileEntry => ({ ...e, path: addRoot(base, e.path), parentPath: addRoot(base, e.parentPath) });
  return {
    ...inner,
    id,
    rootName,
    async list(path, options) {
      const page = await inner.list(addRoot(base, path), options);
      return { ...page, items: page.items.map(rebase) };
    },
    stat: inner.stat && (async (entry, signal) => rebase(await inner.stat!(outside(entry), signal))),
    createFolder: inner.createFolder && (async (parent, name) => maybe(await inner.createFolder!(addRoot(base, parent), name))),
    rename: inner.rename && (async (entry, name) => maybe(await inner.rename!(outside(entry), name))),
    move: inner.move && ((entries, target) => inner.move!(entries.map(outside), addRoot(base, target))),
    copy: inner.copy && ((entries, target) => inner.copy!(entries.map(outside), addRoot(base, target))),
    delete: inner.delete && ((entries) => inner.delete!(entries.map(outside))),
    upload: inner.upload && ((target, file, options) => inner.upload!(addRoot(base, target), file, options)),
    download: inner.download && ((entries) => inner.download!(entries.map(outside))),
    previewUrl: inner.previewUrl && ((entry) => inner.previewUrl!(outside(entry))),
    thumbnailUrl: inner.thumbnailUrl && ((entry) => inner.thumbnailUrl!(outside(entry)))
  };
}

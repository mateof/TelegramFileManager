/**
 * Reading documents for the viewers: a window of a text file (the start or
 * the end, so big logs open at once) and whole binary files (Word, Excel)
 * up to a limit. Same-origin cookie auth, like the media URLs.
 */

/** Bytes of a text file shown at once (start or end). */
export const TEXT_WINDOW_BYTES = 2 * 1024 * 1024;
/** CSV/TSV: a bigger window, since a table is the point. */
export const TABLE_WINDOW_BYTES = 8 * 1024 * 1024;
/** Word and Excel files above this size are offered as a download. */
export const BINARY_MAX_BYTES = 30 * 1024 * 1024;

export class TooLargeError extends Error {
  constructor() {
    super('too large');
  }
}

export interface TextWindow {
  text: string;
  /** Which part of the file this is; `all` when the whole file fits. */
  part: 'all' | 'start' | 'end';
  /** Size of the whole file, when known. */
  total?: number;
}

/** Total size from `Content-Range: bytes a-b/total` (or the length of a full answer). */
function totalOf(res: Response): number | undefined {
  const range = res.headers.get('Content-Range');
  const fromRange = range ? Number(range.split('/')[1]) : NaN;
  if (Number.isFinite(fromRange)) return fromRange;
  const length = Number(res.headers.get('Content-Length'));
  return res.status === 200 && Number.isFinite(length) && length > 0 ? length : undefined;
}

/** Reads at most `max` bytes of the body: the first ones, or the last ones with `keepEnd`. */
async function readBytes(res: Response, max: number, keepEnd = false): Promise<{ bytes: Uint8Array; cut: boolean }> {
  const reader = res.body?.getReader();
  if (!reader) {
    const all = new Uint8Array(await res.arrayBuffer());
    if (all.length <= max) return { bytes: all, cut: false };
    return { bytes: keepEnd ? all.slice(all.length - max) : all.slice(0, max), cut: true };
  }
  const chunks: Uint8Array[] = [];
  let length = 0;
  let cut = false;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    chunks.push(value);
    length += value.length;
    if (length <= max) continue;
    cut = true;
    if (!keepEnd) {
      await reader.cancel();
      break;
    }
    // Keep only the last `max` bytes while the rest streams by
    while (chunks.length > 1 && length - chunks[0].length >= max) length -= chunks.shift()!.length;
  }
  const joined = new Uint8Array(length);
  let offset = 0;
  for (const chunk of chunks) {
    joined.set(chunk, offset);
    offset += chunk.length;
  }
  if (joined.length <= max) return { bytes: joined, cut };
  return { bytes: keepEnd ? joined.slice(joined.length - max) : joined.slice(0, max), cut: true };
}

/**
 * Text of some bytes: UTF-16 with a BOM, else UTF-8, else Windows-1252 (old
 * Spanish .txt, .nfo and subtitles). A window cut in the middle of a UTF-8
 * character is trimmed first so it still reads as UTF-8.
 */
export function decodeText(bytes: Uint8Array, cutAtStart = false, cutAtEnd = false): string {
  if (bytes[0] === 0xff && bytes[1] === 0xfe) return new TextDecoder('utf-16le').decode(bytes.subarray(2));
  if (bytes[0] === 0xfe && bytes[1] === 0xff) return new TextDecoder('utf-16be').decode(bytes.subarray(2));
  let start = 0;
  let end = bytes.length;
  if (cutAtStart) {
    // Continuation bytes (10xxxxxx) of a character that began before the window
    while (start < Math.min(end, 3) && (bytes[start] & 0xc0) === 0x80) start++;
  }
  if (cutAtEnd) {
    // A lead byte whose continuation bytes are past the window
    for (let i = end - 1; i >= Math.max(start, end - 4); i--) {
      const b = bytes[i];
      if ((b & 0xc0) === 0x80) continue;
      const needed = b >= 0xf0 ? 4 : b >= 0xe0 ? 3 : b >= 0xc0 ? 2 : 1;
      if (end - i < needed) end = i;
      break;
    }
  }
  const slice = bytes.subarray(start, end);
  try {
    return new TextDecoder('utf-8', { fatal: true, ignoreBOM: false }).decode(slice);
  } catch {
    return new TextDecoder('windows-1252').decode(slice);
  }
}

/** Drops the line cut by the window edge (a log line half shown helps nobody). */
export function trimPartialLines(text: string, part: TextWindow['part']): string {
  if (part === 'start') {
    const last = text.lastIndexOf('\n');
    return last > 0 ? text.slice(0, last) : text;
  }
  if (part === 'end') {
    const first = text.indexOf('\n');
    return first >= 0 && first < text.length - 1 ? text.slice(first + 1) : text;
  }
  return text;
}

/**
 * The whole text file when it fits in `window` bytes, else its start or its
 * end (`from`). `size` (when the listing knows it) lets the end be asked
 * with an exact Range.
 */
export async function fetchTextWindow(
  url: string,
  { from = 'start', size, window = TEXT_WINDOW_BYTES, signal }: { from?: 'start' | 'end'; size?: number; window?: number; signal?: AbortSignal }
): Promise<TextWindow> {
  let known = size;
  if (from === 'end' && !known) {
    // The end needs the size: ask for one byte to read it from Content-Range
    const probe = await fetch(url, { signal, credentials: 'same-origin', headers: { Range: 'bytes=0-0' } });
    known = totalOf(probe);
    await probe.body?.cancel();
  }
  const wantsEnd = from === 'end' && (known === undefined || known > window);
  const range = wantsEnd && known ? `bytes=${known - window}-${known - 1}` : `bytes=0-${window - 1}`;
  const res = await fetch(url, { signal, credentials: 'same-origin', headers: { Range: range } });
  if (!res.ok) throw new Error(String(res.status));
  const total = totalOf(res) ?? known;
  // A server that ignores Range answers 200 with the whole file: keep its last bytes
  const { bytes, cut } = await readBytes(res, window, wantsEnd);
  const partial = cut || (total !== undefined && total > bytes.length);
  const part: TextWindow['part'] = !partial ? 'all' : wantsEnd ? 'end' : 'start';
  const text = decodeText(bytes, part === 'end', part === 'start');
  return { text: trimPartialLines(text, part), part, total };
}

/** A whole file as a Blob; {@link TooLargeError} above `max` bytes. */
export async function fetchBlob(url: string, { size, max = BINARY_MAX_BYTES, signal }: { size?: number; max?: number; signal?: AbortSignal }): Promise<Blob> {
  if (size && size > max) throw new TooLargeError();
  const res = await fetch(url, { signal, credentials: 'same-origin' });
  if (!res.ok) throw new Error(String(res.status));
  const { bytes, cut } = await readBytes(res, max);
  if (cut) throw new TooLargeError();
  return new Blob([bytes as BlobPart], { type: res.headers.get('Content-Type') ?? '' });
}

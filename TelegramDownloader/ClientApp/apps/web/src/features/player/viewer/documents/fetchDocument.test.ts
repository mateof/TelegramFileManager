import { afterEach, describe, expect, it, vi } from 'vitest';
import { decodeText, fetchBlob, fetchTextWindow, TooLargeError, trimPartialLines } from './fetchDocument';

const bytes = (text: string) => new TextEncoder().encode(text);

/** A server holding `content` that honours `Range: bytes=a-b` (or ignores it with `ignoreRange`). */
function serve(content: Uint8Array, { ignoreRange = false } = {}) {
  const fetchMock = vi.fn(async (_url: string, init?: RequestInit) => {
    const range = new Headers(init?.headers).get('Range');
    const match = range && /bytes=(\d+)-(\d+)/.exec(range);
    if (ignoreRange || !match) return new Response(content.slice(), { status: 200, headers: { 'Content-Length': String(content.length) } });
    const start = Number(match[1]);
    const end = Math.min(Number(match[2]), content.length - 1);
    return new Response(content.slice(start, end + 1), {
      status: 206,
      headers: { 'Content-Range': `bytes ${start}-${end}/${content.length}` }
    });
  });
  vi.stubGlobal('fetch', fetchMock);
  return fetchMock;
}

afterEach(() => vi.unstubAllGlobals());

describe('decodeText', () => {
  it('reads UTF-8', () => {
    expect(decodeText(bytes('Canción ñ €'))).toBe('Canción ñ €');
  });

  it('reads UTF-16 files with a byte order mark (Windows logs)', () => {
    const utf16 = new Uint8Array([0xff, 0xfe, 0x48, 0x00, 0xf3, 0x00]);
    expect(decodeText(utf16)).toBe('Hó');
  });

  it('falls back to Windows-1252 for old Spanish text files', () => {
    expect(decodeText(new Uint8Array([0x43, 0x61, 0x6e, 0x63, 0x69, 0xf3, 0x6e]))).toBe('Canción');
  });

  it('still reads UTF-8 when the window cuts a character at either edge', () => {
    const word = bytes('ñañ'); // c3 b1 61 c3 b1
    expect(decodeText(word.slice(0, 4), false, true)).toBe('ña');
    expect(decodeText(word.slice(1), true, false)).toBe('añ');
  });
});

describe('trimPartialLines', () => {
  it('drops the line cut by the edge of the window', () => {
    expect(trimPartialLines('one\ntwo\nthr', 'start')).toBe('one\ntwo');
    expect(trimPartialLines('ne\ntwo\nthree', 'end')).toBe('two\nthree');
    expect(trimPartialLines('one\ntwo', 'all')).toBe('one\ntwo');
  });
});

describe('fetchTextWindow', () => {
  it('reads a small file whole', async () => {
    serve(bytes('line 1\nline 2'));
    expect(await fetchTextWindow('/f', { window: 100 })).toEqual({ text: 'line 1\nline 2', part: 'all', total: 13 });
  });

  it('reads the start of a big file', async () => {
    serve(bytes('aaaa\nbbbb\ncccc\ndddd'));
    const result = await fetchTextWindow('/f', { window: 12 });
    expect(result).toEqual({ text: 'aaaa\nbbbb', part: 'start', total: 19 });
  });

  it('reads the end of a big file with an exact Range', async () => {
    const fetchMock = serve(bytes('aaaa\nbbbb\ncccc\ndddd'));
    const result = await fetchTextWindow('/f', { from: 'end', size: 19, window: 12 });
    expect(new Headers(fetchMock.mock.calls[0][1]?.headers).get('Range')).toBe('bytes=7-18');
    expect(result).toEqual({ text: 'cccc\ndddd', part: 'end', total: 19 });
  });

  it('asks the size first when it needs the end and the listing did not know it', async () => {
    const fetchMock = serve(bytes('aaaa\nbbbb\ncccc\ndddd'));
    const result = await fetchTextWindow('/f', { from: 'end', window: 12 });
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(result.part).toBe('end');
    expect(result.text).toBe('cccc\ndddd');
  });

  it('keeps the last bytes when the server ignores Range', async () => {
    serve(bytes('aaaa\nbbbb\ncccc\ndddd'), { ignoreRange: true });
    const result = await fetchTextWindow('/f', { from: 'end', size: 19, window: 12 });
    expect(result).toEqual({ text: 'cccc\ndddd', part: 'end', total: 19 });
  });

  it('fails on an error answer', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response('nope', { status: 404 })));
    await expect(fetchTextWindow('/f', {})).rejects.toThrow('404');
  });
});

describe('fetchBlob', () => {
  it('does not download a file known to be too large', async () => {
    const fetchMock = serve(bytes('x'));
    await expect(fetchBlob('/f', { size: 100, max: 10 })).rejects.toBeInstanceOf(TooLargeError);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it('stops reading a file that turns out too large', async () => {
    serve(bytes('0123456789abcdef'), { ignoreRange: true });
    await expect(fetchBlob('/f', { max: 10 })).rejects.toBeInstanceOf(TooLargeError);
  });

  it('gives the whole file', async () => {
    serve(bytes('hello'), { ignoreRange: true });
    const blob = await fetchBlob('/f', { max: 10 });
    expect(await blob.text()).toBe('hello');
  });
});

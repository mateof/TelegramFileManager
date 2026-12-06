import type { ApiAudioInfoDto } from '@tfm/api-client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('@/lib/api', () => ({ api: { files: { audioInfo: vi.fn() }, system: { capabilities: vi.fn() } } }));

const { api } = await import('@/lib/api');
const { resetServerFeatures } = await import('@/lib/serverFeatures');
const info = await import('./audioInfo');
const { describeEntry } = await import('./describeEntry');
const { toTrack, toEntry } = await import('./entries');

const audioInfo = vi.mocked(api.files.audioInfo);
const capabilities = vi.mocked(api.system.capabilities);

const answer = (ids: string[]): ApiAudioInfoDto[] =>
  ids.map((id) => ({ fileId: id, title: `T ${id}`, performer: 'P', duration: 200, hasCover: true, coverUrl: `/thumb/${id}` }));

beforeEach(() => {
  info.__resetAudioInfoForTests();
  resetServerFeatures();
  audioInfo.mockReset();
  capabilities.mockReset();
  capabilities.mockResolvedValue({ apiVersion: 1, serverVersion: 'x', features: ['files.audioInfo'] });
  audioInfo.mockImplementation(async (_c, body) => answer(body.fileIds));
});

afterEach(() => vi.clearAllMocks());

describe('audio info', () => {
  it('splits the ids into batches of 500', () => {
    const ids = Array.from({ length: 1201 }, (_, i) => `f${i}`);
    expect(info.batches(ids).map((b) => b.length)).toEqual([500, 500, 201]);
  });

  it('asks in batches, merges the answers and caches them per channel', async () => {
    const ids = Array.from({ length: 501 }, (_, i) => `f${i}`);
    await info.loadAudioInfo('42', ids);
    expect(audioInfo).toHaveBeenCalledTimes(2);
    expect(audioInfo.mock.calls[0][1].fileIds).toHaveLength(500);
    expect(audioInfo.mock.calls[1][1].fileIds).toEqual(['f500']);
    expect(info.getAudioInfo('42', 'f7')).toEqual({ title: 'T f7', performer: 'P', duration: 200, coverUrl: '/thumb/f7' });
    expect(info.getAudioInfo('43', 'f7')).toBeUndefined(); // another channel

    await info.loadAudioInfo('42', ['f1', 'f2', 'new']);
    expect(audioInfo).toHaveBeenCalledTimes(3);
    expect(audioInfo.mock.calls[2][1].fileIds).toEqual(['new']); // only what is not known
  });

  it('keeps collections apart and sends their id', async () => {
    await info.loadAudioInfo('42', ['a'], 'col');
    expect(audioInfo.mock.calls[0][1]).toEqual({ fileIds: ['a'], collectionId: 'col' });
    expect(info.getAudioInfo('42', 'a', 'col')?.title).toBe('T a');
    expect(info.getAudioInfo('42', 'a')).toBeUndefined();
  });

  it('remembers files Telegram has nothing for, and ignores failures', async () => {
    audioInfo.mockResolvedValueOnce([{ fileId: 'a', hasCover: false }]);
    await info.loadAudioInfo('42', ['a', 'b']);
    expect(info.getAudioInfo('42', 'a')).toBeNull();
    expect(info.getAudioInfo('42', 'b')).toBeNull(); // missing from the answer

    audioInfo.mockRejectedValueOnce(new Error('boom'));
    await expect(info.loadAudioInfo('42', ['c'])).resolves.toBeUndefined();
    expect(info.getAudioInfo('42', 'c')).toBeUndefined(); // asked again later
  });

  it('does not call an older server without the capability', async () => {
    capabilities.mockResolvedValue({ apiVersion: 1, serverVersion: 'x', features: [] });
    await info.loadAudioInfo('42', ['a']);
    expect(audioInfo).not.toHaveBeenCalled();
    expect(info.getAudioInfo('42', 'a')).toBeNull();
  });

  it('labels and describes audio rows', async () => {
    expect(info.audioInfoLabel({ title: 'Song', performer: 'Band' })).toBe('Band – Song');
    expect(info.audioInfoLabel({ title: 'Song' })).toBe('Song');
    const song = toEntry({ id: 's', name: 'Album.flac', path: '/', isFile: true, size: 1, category: 'Audio', type: '.flac' } as never);
    const cue = toEntry({ id: 'c', name: 'album.cue', path: '/', isFile: true, size: 1, category: 'Document', type: '.cue' } as never);
    const other = toEntry({ id: 'o', name: 'other.mp3', path: '/', isFile: true, size: 1, category: 'Audio', type: '.mp3' } as never);
    const entries = [song, cue, other];
    expect(describeEntry(song, entries, { title: 'Song', performer: 'Band', duration: 225 })).toEqual({ subtitle: 'Band – Song', meta: ['3:45'], badge: 'CUE' });
    expect(describeEntry(cue, entries, undefined)).toEqual({ subtitle: undefined, meta: undefined, badge: 'CUE' });
    expect(describeEntry(other, entries, null)).toBeUndefined();
  });

  it('queued tracks start with the Telegram details', async () => {
    await info.loadAudioInfo('42', ['s']);
    const song = toEntry({ id: 's', name: 'track01.mp3', path: '/', isFile: true, size: 1, category: 'Audio', type: '.mp3', contentUrl: '/c/s' } as never);
    expect(toTrack(song, { channelId: '42' })).toMatchObject({ title: 'T s', artist: 'P', durationSeconds: 200, coverUrl: '/thumb/s', url: '/c/s' });
    expect(toTrack(song, { channelId: '99' })).toMatchObject({ title: 'track01', artist: undefined });
  });
});

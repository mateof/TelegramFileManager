import type { ApiCueSheetDto, ApiFileDto } from '@tfm/api-client';
import { describe, expect, it, vi } from 'vitest';

vi.mock('@/lib/api', () => ({ api: { files: { audioInfo: vi.fn() }, system: { capabilities: vi.fn() } } }));

const { cueRows, cueTrackToAudio, isCueName, playableFrom } = await import('./cueModel');

const file = (id: string, name: string): ApiFileDto =>
  ({
    id,
    name,
    path: '/music/',
    isFile: true,
    size: 300_000_000,
    category: 'Audio',
    contentUrl: `/api/v1/channels/1/files/${id}/content`,
    playbackUrl: `/api/v1/channels/1/files/${id}/content`
  }) as ApiFileDto;

const sheet: ApiCueSheetDto = {
  id: 'cue1',
  name: 'Album.cue',
  title: 'The Album',
  performer: 'The Band',
  date: '1999',
  genre: 'Rock',
  missingFiles: ['bonus.wav'],
  tracks: [
    { number: 1, title: 'Intro', performer: null, start: 0, end: 62.5, fileName: 'Album.wav', file: file('f1', 'Album.flac') },
    { number: 2, title: '', performer: 'Guest', start: 62.5, end: 300, fileName: 'Album.wav', file: file('f1', 'Album.flac') },
    { number: 3, title: 'Outro', start: 300, end: null, fileName: 'Album.wav', file: file('f1', 'Album.flac') },
    { number: 4, title: 'Bonus', start: 0, end: null, fileName: 'bonus.wav', file: null }
  ]
};

describe('cue sheet → player tracks', () => {
  it('maps a track to a clip of its file', () => {
    const track = cueTrackToAudio(sheet, sheet.tracks[0], { channelId: '1', sourceName: 'Music' });
    expect(track).toEqual({
      id: 'cue:cue1#1',
      title: 'Intro',
      artist: 'The Band',
      album: 'The Album',
      source: 'Music',
      url: '/api/v1/channels/1/files/f1/content',
      channelId: '1',
      fileId: 'f1',
      localPath: undefined,
      size: 300_000_000,
      clip: { start: 0, end: 62.5 }
    });
  });

  it('falls back to "Track N" and to the track performer, and plays the last track to the end of the file', () => {
    const second = cueTrackToAudio(sheet, sheet.tracks[1], { channelId: '1' });
    expect(second?.title).toBe('Track 2');
    expect(second?.artist).toBe('Guest');
    expect(cueTrackToAudio(sheet, sheet.tracks[2], { channelId: '1' })?.clip).toEqual({ start: 300, end: null });
  });

  it('has no track for a missing file', () => {
    expect(cueTrackToAudio(sheet, sheet.tracks[3], { channelId: '1' })).toBeNull();
  });

  it('local sheets use local paths', () => {
    const track = cueTrackToAudio({ ...sheet, id: 'music/Album.cue' }, { ...sheet.tracks[0], file: file('music/Album.flac', 'Album.flac') }, { local: true });
    expect(track?.id).toBe('cue:local:music/Album.cue#1');
    expect(track?.localPath).toBe('music/Album.flac');
    expect(track?.channelId).toBeUndefined();
    expect(track?.fileId).toBeUndefined();
  });

  it('builds the rows with durations, and the playable queue from a track', () => {
    const rows = cueRows(sheet, { channelId: '1' });
    expect(rows.map((r) => [r.number, r.title, r.duration])).toEqual([
      [1, 'Intro', 62.5],
      [2, 'Track 2', 237.5],
      [3, 'Outro', undefined],
      [4, 'Bonus', undefined]
    ]);
    expect(rows[3].track).toBeNull();
    const all = playableFrom(rows);
    expect(all.tracks.map((t) => t.id)).toEqual(['cue:cue1#1', 'cue:cue1#2', 'cue:cue1#3']);
    expect(all.index).toBe(0);
    expect(playableFrom(rows, 3).index).toBe(2);
  });

  it('recognises cue files', () => {
    expect(isCueName('Album.CUE')).toBe(true);
    expect(isCueName('Album.cue.txt')).toBe(false);
  });
});

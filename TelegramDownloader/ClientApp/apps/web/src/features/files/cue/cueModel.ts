import type { ApiCueSheetDto, ApiCueTrackDto } from '@tfm/api-client';
import type { AudioTrack } from '@/features/player/public';
import { t } from '@/i18n';
import { audioUrlOf } from '../entries';

/** Where a cue sheet lives and how its tracks are labelled in the player. */
export interface CueSource {
  /** Channel of the sheet (undefined for local files). */
  channelId?: string;
  /** Shared collection the sheet is read from. */
  collectionId?: string;
  /** Local files: the URLs of the matched files are local ones. */
  local?: boolean;
  /** Label shown by the player under the title (channel name, "Local files"...). */
  sourceName?: string;
}

/** One row of the cue sheet dialog. */
export interface CueRow {
  number: number;
  title: string;
  performer?: string;
  /** Seconds (end - start); undefined for the last track of a file (its end is the end of the file). */
  duration?: number;
  /** The player track, or null when its audio file is missing. */
  track: AudioTrack | null;
  /** The file name as written in the sheet (shown for missing files). */
  fileName: string;
}

const clean = (s: string | null | undefined) => (s?.trim() ? s.trim() : undefined);

/** "Track 3" when the sheet has no title for it. */
export function cueTrackTitle(track: Pick<ApiCueTrackDto, 'number' | 'title'>): string {
  return clean(track.title) ?? t('Track {number}', { number: track.number });
}

/** A cue track as a player track: the matched file clipped to the track. */
export function cueTrackToAudio(sheet: ApiCueSheetDto, track: ApiCueTrackDto, source: CueSource): AudioTrack | null {
  const file = track.file;
  if (!file) return null;
  const url = audioUrlOf(file);
  if (!url) return null;
  const end = track.end != null && track.end > track.start ? track.end : null;
  return {
    id: `cue:${source.local ? 'local:' : ''}${sheet.id}#${track.number}`,
    title: cueTrackTitle(track),
    artist: clean(track.performer) ?? clean(sheet.performer),
    album: clean(sheet.title),
    source: source.sourceName,
    url,
    channelId: source.local ? undefined : source.channelId,
    fileId: source.local ? undefined : file.id,
    localPath: source.local ? file.id : undefined,
    size: file.size,
    clip: { start: Math.max(0, track.start), end }
  };
}

/** The rows of a sheet, in its order. */
export function cueRows(sheet: ApiCueSheetDto, source: CueSource): CueRow[] {
  return (sheet.tracks ?? []).map((track) => {
    const end = track.end != null && track.end > track.start ? track.end : undefined;
    return {
      number: track.number,
      title: cueTrackTitle(track),
      performer: clean(track.performer) ?? clean(sheet.performer),
      duration: end !== undefined ? end - track.start : undefined,
      track: cueTrackToAudio(sheet, track, source),
      fileName: track.fileName
    };
  });
}

/** The playable tracks of `rows` and where `fromNumber` (a track number) sits among them. */
export function playableFrom(rows: CueRow[], fromNumber?: number): { tracks: AudioTrack[]; index: number } {
  const playable = rows.filter((r) => r.track);
  const tracks = playable.map((r) => r.track as AudioTrack);
  const index = fromNumber === undefined ? 0 : Math.max(0, playable.findIndex((r) => r.number === fromNumber));
  return { tracks, index };
}

/** True for a `.cue` file name. */
export function isCueName(name: string): boolean {
  return /\.cue$/i.test(name);
}

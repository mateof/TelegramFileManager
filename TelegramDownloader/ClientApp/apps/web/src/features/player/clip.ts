import type { AudioTrack } from './public';

/**
 * Clip arithmetic of the player: a track can be a slice of its audio file
 * (cue sheets: one file, many tracks). The <audio> element always works in
 * file time; the store, the UI and the media session work in track time
 * (0 … end - start). Pure functions, tested on their own.
 */

/** Two clips touch when the next one starts this close to where the current one ends. */
const CONTIGUOUS_TOLERANCE_SECONDS = 0.5;

export interface ResolvedClip {
  /** Where the track starts in the file (0 without a clip). */
  start: number;
  /** Where it ends in the file; undefined = the natural end of the file. */
  end?: number;
}

/** The clip of a track, normalised (no clip = the whole file). */
export function clipOf(track: Pick<AudioTrack, 'clip'> | null | undefined): ResolvedClip {
  const clip = track?.clip;
  if (!clip) return { start: 0 };
  const start = Number.isFinite(clip.start) && clip.start > 0 ? clip.start : 0;
  const end = clip.end != null && Number.isFinite(clip.end) && clip.end > start ? clip.end : undefined;
  return end === undefined ? { start } : { start, end };
}

/** True when the track is a slice of its file (not the whole file). */
export function hasClip(track: Pick<AudioTrack, 'clip'> | null | undefined): boolean {
  const c = clipOf(track);
  return c.start > 0 || c.end !== undefined;
}

/** Where the track ends in the file: its clip end, or the file duration (NaN while unknown). */
export function clipEndIn(clip: ResolvedClip, fileDuration: number): number {
  if (clip.end !== undefined) return Number.isFinite(fileDuration) && fileDuration > 0 ? Math.min(clip.end, fileDuration) : clip.end;
  return Number.isFinite(fileDuration) && fileDuration > 0 ? fileDuration : NaN;
}

/** Track duration (NaN while unknown). */
export function clipDuration(clip: ResolvedClip, fileDuration: number): number {
  const end = clipEndIn(clip, fileDuration);
  return Number.isFinite(end) ? Math.max(0, end - clip.start) : NaN;
}

/** File time → track time (never negative; capped at the track duration when known). */
export function toTrackTime(clip: ResolvedClip, fileTime: number, fileDuration: number): number {
  if (!Number.isFinite(fileTime)) return 0;
  const relative = Math.max(0, fileTime - clip.start);
  const duration = clipDuration(clip, fileDuration);
  return Number.isFinite(duration) ? Math.min(relative, duration) : relative;
}

/** Track time → file time (clamped to the clip). */
export function toFileTime(clip: ResolvedClip, trackTime: number, fileDuration: number): number {
  const t = Number.isFinite(trackTime) ? Math.max(0, trackTime) : 0;
  const end = clipEndIn(clip, fileDuration);
  const abs = clip.start + t;
  return Number.isFinite(end) ? Math.min(abs, end) : abs;
}

/** Duration known before the file loads: the clip length, or what the listing said. */
export function knownDuration(track: Pick<AudioTrack, 'clip' | 'durationSeconds'>): number | undefined {
  const clip = clipOf(track);
  if (clip.end !== undefined) return clip.end - clip.start;
  const file = track.durationSeconds;
  return file && file > clip.start ? file - clip.start : undefined;
}

/**
 * `next` continues `current` in the same file without a gap (consecutive cue
 * tracks): the player keeps the source playing and only switches the
 * displayed track at the boundary.
 */
export function continuesInSameFile(current: Pick<AudioTrack, 'url' | 'clip'> | null, next: Pick<AudioTrack, 'url' | 'clip'> | null): boolean {
  if (!current || !next || current.url !== next.url || !next.clip) return false;
  const a = clipOf(current);
  const b = clipOf(next);
  return a.end !== undefined && Math.abs(b.start - a.end) <= CONTIGUOUS_TOLERANCE_SECONDS;
}

/** Buffered ranges of the file, in track time (ranges outside the clip are dropped). */
export function toTrackRanges(clip: ResolvedClip, ranges: { start: number; end: number }[], fileDuration: number): { start: number; end: number }[] {
  if (clip.start === 0 && clip.end === undefined) return ranges;
  const end = clipEndIn(clip, fileDuration);
  const out: { start: number; end: number }[] = [];
  for (const r of ranges) {
    const s = Math.max(r.start, clip.start);
    const e = Number.isFinite(end) ? Math.min(r.end, end) : r.end;
    if (e > s) out.push({ start: s - clip.start, end: e - clip.start });
  }
  return out;
}

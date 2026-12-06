import type { ApiAudioInfoDto } from '@tfm/api-client';
import { create } from 'zustand';
import { api } from '@/lib/api';
import { hasServerFeature } from '@/lib/serverFeatures';

/**
 * The title, performer, duration and cover Telegram keeps for audio
 * documents (`POST /api/v1/channels/{id}/files/audio-info`), read without
 * downloading the files. The channel listings ask for the audio files they
 * show, in the background; the rows and the tracks queued from them use the
 * answers. Kept in memory per channel (or shared collection) + file id.
 */

export const AUDIO_INFO_FEATURE = 'files.audioInfo';
/** Most ids one request may carry (the server limit). */
export const AUDIO_INFO_BATCH = 500;

export interface AudioInfo {
  title?: string;
  performer?: string;
  /** Seconds. */
  duration?: number;
  coverUrl?: string;
}

interface AudioInfoState {
  /** null = asked, Telegram has nothing for the file. */
  byKey: Record<string, AudioInfo | null>;
}

export const useAudioInfo = create<AudioInfoState>()(() => ({ byKey: {} }));

const inflight = new Set<string>();

/** Cache scope of a channel, or of a shared collection of it. */
export function audioInfoScope(channelId: string, collectionId?: string): string {
  return collectionId ? `${channelId}@${collectionId}` : channelId;
}

/** Store key of a file. */
export function audioInfoKey(scope: string, fileId: string): string {
  return `${scope}:${fileId}`;
}

/** What is known of a file: details, null (nothing) or undefined (not asked yet). */
export function getAudioInfo(channelId: string, fileId: string, collectionId?: string): AudioInfo | null | undefined {
  return useAudioInfo.getState().byKey[audioInfoKey(audioInfoScope(channelId, collectionId), fileId)];
}

/** The useful part of an answer, or null when Telegram has nothing. */
export function toAudioInfo(dto: ApiAudioInfoDto): AudioInfo | null {
  const info: AudioInfo = {};
  if (dto.title?.trim()) info.title = dto.title.trim();
  if (dto.performer?.trim()) info.performer = dto.performer.trim();
  if (dto.duration && dto.duration > 0) info.duration = dto.duration;
  if (dto.hasCover && dto.coverUrl) info.coverUrl = dto.coverUrl;
  return Object.keys(info).length ? info : null;
}

/** "Performer – Title", or whichever of the two is known. */
export function audioInfoLabel(info: AudioInfo | null | undefined): string | undefined {
  if (!info) return undefined;
  if (info.performer && info.title) return `${info.performer} – ${info.title}`;
  return info.title ?? info.performer;
}

/** Splits `items` into chunks of at most `size`. */
export function batches<T>(items: T[], size = AUDIO_INFO_BATCH): T[][] {
  const out: T[][] = [];
  for (let i = 0; i < items.length; i += size) out.push(items.slice(i, i + size));
  return out;
}

/**
 * Asks the server for the details of the files not known yet (in batches of
 * 500) and merges the answers into the store. Never throws: a failed batch
 * is simply asked again by a later listing. Ids missing from an answer are
 * remembered as "nothing".
 */
export async function loadAudioInfo(channelId: string, fileIds: string[], collectionId?: string): Promise<void> {
  if (!channelId || fileIds.length === 0) return;
  const scope = audioInfoScope(channelId, collectionId);
  const known = useAudioInfo.getState().byKey;
  const wanted = [...new Set(fileIds)].filter((id) => {
    const key = audioInfoKey(scope, id);
    return !(key in known) && !inflight.has(key);
  });
  if (wanted.length === 0) return;
  wanted.forEach((id) => inflight.add(audioInfoKey(scope, id)));
  try {
    if (!(await hasServerFeature(AUDIO_INFO_FEATURE))) {
      // An older server: remember "nothing" so the listings stop asking
      merge(scope, wanted, []);
      return;
    }
    await Promise.all(
      batches(wanted).map(async (ids) => {
        try {
          const answer = await api.files.audioInfo(channelId, { fileIds: ids, collectionId });
          merge(scope, ids, answer ?? []);
        } catch {
          // Ignored: the listing works without the details
        }
      })
    );
  } finally {
    wanted.forEach((id) => inflight.delete(audioInfoKey(scope, id)));
  }
}

function merge(scope: string, asked: string[], answer: ApiAudioInfoDto[]): void {
  const update: Record<string, AudioInfo | null> = {};
  for (const id of asked) update[audioInfoKey(scope, id)] = null;
  for (const dto of answer) if (dto?.fileId) update[audioInfoKey(scope, dto.fileId)] = toAudioInfo(dto);
  useAudioInfo.setState((s) => ({ byKey: { ...s.byKey, ...update } }));
}

/** Test helper: forget everything. */
export function __resetAudioInfoForTests(): void {
  inflight.clear();
  useAudioInfo.setState({ byKey: {} });
}

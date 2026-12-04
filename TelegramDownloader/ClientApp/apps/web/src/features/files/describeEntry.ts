import { entryMediaKind, type EntryDescription, type FileEntry } from '@tfm/file-manager';
import { useCallback } from 'react';
import { formatTime } from '@/features/player/format';
import { audioInfoKey, audioInfoLabel, audioInfoScope, useAudioInfo, type AudioInfo } from './audioInfo';
import { isCueName } from './cue/cueModel';

const CUE_BADGE = 'CUE';

const baseName = (name: string) => {
  const i = name.lastIndexOf('.');
  return (i > 0 ? name.slice(0, i) : name).toLowerCase();
};

// Base names of the cue sheets of a listing, computed once per listing array
const cueNamesCache = new WeakMap<FileEntry[], Set<string>>();
function cueBaseNames(entries: FileEntry[]): Set<string> {
  let names = cueNamesCache.get(entries);
  if (!names) {
    names = new Set(entries.filter((e) => e.kind === 'file' && isCueName(e.name)).map((e) => baseName(e.name)));
    cueNamesCache.set(entries, names);
  }
  return names;
}

/**
 * What a row of the listing shows besides the file: "Performer – Title" and
 * the duration of Telegram audio, and a "CUE" badge on cue sheets and on the
 * audio file a cue sheet of the same name describes. Pure, for the tests.
 */
export function describeEntry(entry: FileEntry, entries: FileEntry[], info: AudioInfo | null | undefined): EntryDescription | undefined {
  if (entry.kind !== 'file') return undefined;
  const cueBadge = isCueName(entry.name) || (entryMediaKind(entry) === 'audio' && cueBaseNames(entries).has(baseName(entry.name)));
  const subtitle = audioInfoLabel(info);
  const meta = info?.duration ? [formatTime(info.duration)] : undefined;
  if (!cueBadge && !subtitle && !meta) return undefined;
  return { subtitle, meta, badge: cueBadge ? CUE_BADGE : undefined };
}

/**
 * `describeEntry` of a file manager. With a channel it follows the audio
 * details store, so the rows update when the details arrive.
 */
export function useEntryDescriber(channelId?: string, collectionId?: string) {
  const byKey = useAudioInfo((s) => s.byKey);
  const scope = channelId ? audioInfoScope(channelId, collectionId) : null;
  return useCallback(
    (entry: FileEntry, entries: FileEntry[]) => describeEntry(entry, entries, scope ? byKey[audioInfoKey(scope, entry.id)] : undefined),
    [byKey, scope]
  );
}

import { create } from 'zustand';
import type { CueSource } from './cueModel';

/** A cue sheet to open: the entry id (channel) or relative path (local) of the `.cue` file. */
export interface CueRequest extends CueSource {
  /** Channel entry id, or the relative path for local files. */
  id: string;
  name: string;
}

/** State of the cue sheet dialog (the dialog itself is lazy). */
export const useCueSheet = create<{ request: CueRequest | null }>()(() => ({ request: null }));

/** Opens the cue sheet dialog (tracks of the album, play / queue). */
export function openCueSheet(request: CueRequest): void {
  useCueSheet.setState({ request });
}

export function closeCueSheet(): void {
  useCueSheet.setState({ request: null });
}

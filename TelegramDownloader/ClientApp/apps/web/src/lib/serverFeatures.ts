import { api } from './api';

/** `existingFiles` in the transfers: what to do with the files already in the destination. */
export const EXISTING_FILES_FEATURE = 'transfers.existingFiles';

let features: Promise<Set<string>> | null = null;

/** Optional features of the server (`GET /api/mobile/capabilities`; an old server answers 404: none). Cached for the session. */
export function serverFeatures(): Promise<Set<string>> {
  features ??= api.system
    .capabilities()
    .then((c) => new Set(c?.features ?? []))
    .catch(() => {
      features = null; // try again next time (it may have been a network blip)
      return new Set<string>();
    });
  return features;
}

/** True when the server advertises `feature` (false on errors). */
export async function hasServerFeature(feature: string): Promise<boolean> {
  return (await serverFeatures()).has(feature);
}

/** Test helper: forget the cached answer. */
export function resetServerFeatures(): void {
  features = null;
}

import { lazy, Suspense } from 'react';
import { useCueSheet } from './cueStore';

const CueSheetDialog = lazy(() => import('./CueSheetDialog'));

/** Mounts the cue sheet dialog (lazy) while it is open. Rendered by the player slot. */
export function CueSheetSlot() {
  const open = useCueSheet((s) => s.request !== null);
  if (!open) return null;
  return (
    <Suspense fallback={null}>
      <CueSheetDialog />
    </Suspense>
  );
}

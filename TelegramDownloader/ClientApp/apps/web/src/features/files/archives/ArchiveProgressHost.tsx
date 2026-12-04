import { lazy, Suspense, useEffect } from 'react';
import { useArchives } from './archiveStore';

const ArchiveProgressPanel = lazy(() => import('./ArchiveProgressPanel'));

/**
 * Rendered once by the layout, next to the delete progress. At startup it
 * subscribes to `ArchiveProgress` (lazy chunk), so the extractions the server
 * starts after a download show up too; the cards are a lazy chunk loaded
 * with the first operation.
 */
export function ArchiveProgressHost() {
  const any = useArchives((s) => s.ops.length > 0);
  useEffect(() => {
    void import('./archiveTracker').then((m) => m.listenToArchiveProgress());
  }, []);
  if (!any) return null;
  return (
    <Suspense fallback={null}>
      <ArchiveProgressPanel />
    </Suspense>
  );
}

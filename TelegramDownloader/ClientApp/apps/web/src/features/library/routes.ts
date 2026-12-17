import type { RouteObject } from 'react-router';
import { lazyPage } from '@/app/lazyPage';

/** Routes of the library feature (relative to /app). Owned by the library feature. */
export const routes: RouteObject[] = [
  { path: 'library', lazy: lazyPage(() => import('./pages/LibraryPage')) },
  { path: 'library/review', lazy: lazyPage(() => import('./pages/LibraryReviewPage')) },
  { path: 'library/items/:id', lazy: lazyPage(() => import('./pages/LibraryItemPage')) },
  { path: 'library/people/:id', lazy: lazyPage(() => import('./pages/LibraryPersonPage')) },
  { path: 'library/collections/:id', lazy: lazyPage(() => import('./pages/LibraryCollectionPage')) },
  { path: 'library/sagas', lazy: lazyPage(() => import('./pages/LibrarySagasPage')) },
  { path: 'library/lists', lazy: lazyPage(() => import('./pages/LibraryListsPage')) },
  { path: 'library/lists/:id', lazy: lazyPage(() => import('./pages/LibraryListPage')) },
  // movies | series | documentaries | all (anything else redirects to the home page)
  { path: 'library/:section', lazy: lazyPage(() => import('./pages/LibrarySectionPage')) }
];

import type { RouteObject } from 'react-router';
import { lazyPage } from '@/app/lazyPage';

/** Routes of the audiobooks feature (relative to /app). */
export const routes: RouteObject[] = [
  { path: 'audiobooks', lazy: lazyPage(() => import('./pages/AudiobooksPage')) },
  { path: 'audiobooks/review', lazy: lazyPage(() => import('./pages/AudiobooksReviewPage')) },
  { path: 'audiobooks/:id', lazy: lazyPage(() => import('./pages/AudiobookPage')) }
];

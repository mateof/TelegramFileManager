import type { RouteObject } from 'react-router';
import { lazyPage } from '@/app/lazyPage';

/** Routes of the temporary folder feature (relative to /app). */
export const routes: RouteObject[] = [{ path: 'temp/*', lazy: lazyPage(() => import('./pages/TempFolderPage')) }];

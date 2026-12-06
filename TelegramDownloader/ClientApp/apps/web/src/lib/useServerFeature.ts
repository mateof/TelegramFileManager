import { useQuery } from '@tanstack/react-query';
import { serverFeatures } from './serverFeatures';

/** True when the server advertises `feature` (false while loading or on old servers). */
export function useServerFeature(feature: string): boolean {
  const { data } = useQuery({ queryKey: ['server-features'], queryFn: serverFeatures, staleTime: Infinity });
  return data?.has(feature) ?? false;
}

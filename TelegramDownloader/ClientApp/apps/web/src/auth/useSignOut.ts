import { confirm } from '@tfm/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useCallback } from 'react';
import { t } from '@/i18n';
import { api } from '@/lib/api';
import { queryKeys } from '@/lib/queryKeys';
import { stopRealtime } from '@/lib/realtime';
import { forgetProfileChoice } from './profileChoice';

/**
 * Signs out of this browser after asking first, and goes back to the login
 * screen. The session state is asked again *before* dropping the rest of the
 * cache: clearing it first also dropped that query, so the gate kept the old
 * "signed in" answer and the app stayed open.
 */
export function useSignOut() {
  const qc = useQueryClient();
  const mutation = useMutation({
    mutationFn: () => api.webAuth.logout(),
    onSettled: async () => {
      // The next sign-in asks "Who is watching?" again.
      forgetProfileChoice();
      await stopRealtime();
      await qc.refetchQueries({ queryKey: queryKeys.webAuthStatus });
      qc.removeQueries({ predicate: (q) => q.queryKey[0] !== queryKeys.webAuthStatus[0] });
    }
  });
  const { mutate } = mutation;

  const signOut = useCallback(async () => {
    const ok = await confirm({
      title: t('Sign out?'),
      description: t('You will need the password or a passkey to get back in on this browser.'),
      confirmLabel: t('Sign out'),
      destructive: true
    });
    if (ok) mutate();
  }, [mutate]);

  return { signOut, isPending: mutation.isPending };
}

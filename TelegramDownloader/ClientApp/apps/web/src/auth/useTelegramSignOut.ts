import { confirm, toast } from '@tfm/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useCallback } from 'react';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { queryKeys } from '@/lib/queryKeys';

/**
 * Closes the Telegram session of the server after a warning: every browser and
 * app loses access to the channels until someone signs in to Telegram again.
 */
export function useTelegramSignOut() {
  const qc = useQueryClient();
  const mutation = useMutation({
    mutationFn: () => api.auth.logout(),
    onSuccess: async () => {
      // Ask again before dropping the rest, so the gate sees the session is gone.
      await qc.refetchQueries({ queryKey: queryKeys.telegramStatus });
      qc.removeQueries({ predicate: (q) => q.queryKey[0] !== queryKeys.webAuthStatus[0] && q.queryKey[0] !== queryKeys.telegramStatus[0] });
    },
    onError: (error) => toast.error(t('Could not sign out of Telegram'), { description: errorMessage(error) })
  });
  const { mutate } = mutation;

  const signOut = useCallback(async () => {
    const ok = await confirm({
      title: t('Sign out of Telegram?'),
      description: t('The server closes its Telegram session: every browser and app loses access to the channels, and transfers in progress stop, until you sign in to Telegram again with the QR code or the phone number.'),
      confirmLabel: t('Sign out of Telegram'),
      destructive: true
    });
    if (ok) mutate();
  }, [mutate]);

  return { signOut, isPending: mutation.isPending };
}

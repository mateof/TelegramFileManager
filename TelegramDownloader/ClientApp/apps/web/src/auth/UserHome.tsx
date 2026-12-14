import type { WebAuthUserDto } from '@tfm/api-client';
import { Button, Field, Input, toast } from '@tfm/ui';
import { useMutation } from '@tanstack/react-query';
import { KeyRound, LogOut, ShieldOff, UsersRound } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { AuthShell } from './AuthShell';
import { useProfilePicker } from './profileChoice';
import { useSignOut } from './useSignOut';

const MIN_PASSWORD_LENGTH = 8;

/**
 * What a user who is not the administrator sees while it has no permissions:
 * who it is, its password and signing out.
 */
export function UserHome({ user }: { user: WebAuthUserDto }) {
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const logout = useSignOut();
  const openProfiles = useProfilePicker((p) => p.setOpen);
  const change = useMutation({
    mutationFn: () => api.webAuth.changePassword({ currentPassword: current, newPassword: next }),
    onSuccess: () => {
      setCurrent('');
      setNext('');
      toast.success(t('Password changed'));
    }
  });
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (current && next.length >= MIN_PASSWORD_LENGTH) change.mutate();
  };

  return (
    <AuthShell title={t('Hello, {name}', { name: user.name })} subtitle={t('The administrator has not given you access to anything yet.')}>
      <div className="flex flex-col gap-6">
        <div className="flex items-center gap-3 rounded-xl border border-border bg-surface-2 p-4 text-sm text-fg-muted">
          <ShieldOff className="size-5 shrink-0" />
          {t('When you are given access, sign in again or reload this page.')}
        </div>
        {user.isProfile ? (
          // A profile has no password: it goes back to "Who is watching?".
          <Button variant="secondary" icon={<UsersRound />} onClick={() => openProfiles(true)}>
            {t('Switch profile')}
          </Button>
        ) : (
          <form onSubmit={submit} className="flex flex-col gap-3">
            <Field label={t('Current password')}>
              {({ id }) => <Input id={id} type="password" autoComplete="current-password" value={current} onChange={(e) => setCurrent(e.target.value)} leading={<KeyRound />} />}
            </Field>
            <Field
              label={t('New password')}
              hint={t('At least {count} characters.', { count: MIN_PASSWORD_LENGTH })}
              error={change.isError ? errorMessage(change.error) : undefined}
            >
              {({ id, describedBy }) => (
                <Input id={id} type="password" autoComplete="new-password" value={next} onChange={(e) => setNext(e.target.value)} aria-describedby={describedBy} leading={<KeyRound />} />
              )}
            </Field>
            <Button type="submit" variant="secondary" loading={change.isPending} disabled={!current || next.length < MIN_PASSWORD_LENGTH}>
              {t('Change password')}
            </Button>
          </form>
        )}
        <Button variant="ghost" icon={<LogOut />} loading={logout.isPending} onClick={() => void logout.signOut()}>
          {t('Sign out')}
        </Button>
      </div>
    </AuthShell>
  );
}

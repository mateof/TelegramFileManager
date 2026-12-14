import { ApiErrorCodes, isApiError, type WebAuthProfileDto } from '@tfm/api-client';
import { Avatar, Button, Checkbox, cn, Input, Skeleton } from '@tfm/ui';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, Lock, LogOut } from 'lucide-react';
import { useId, useState, type FormEvent } from 'react';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { AuthShell } from './AuthShell';
import { applyProfileStatus, profileChosen, rememberedProfile } from './profileChoice';
import { useSignOut } from './useSignOut';

const PIN_MIN = 4;
const PIN_MAX = 8;

function pinError(error: unknown): string {
  if (isApiError(error) && error.code === ApiErrorCodes.InvalidPin) return t('Wrong PIN');
  if (isApiError(error) && error.code === ApiErrorCodes.TooManyAttempts) return t('Too many wrong PINs. Wait a few minutes and try again.');
  return errorMessage(error);
}

/**
 * "Who is watching?": the administrator and its profiles. A profile with a
 * PIN (also the administrator) asks for it; "remember" makes the next opening
 * of the app go straight in with the profile chosen.
 */
export function ProfilePicker({ onCancel }: { onCancel?: () => void }) {
  const qc = useQueryClient();
  const rememberId = useId();
  const profiles = useQuery({ queryKey: ['web-auth', 'profiles'], queryFn: ({ signal }) => api.webAuth.profiles(signal), staleTime: 0 });
  const [chosen, setChosen] = useState<WebAuthProfileDto | null>(null);
  const [pin, setPin] = useState('');
  const [remember, setRemember] = useState(rememberedProfile);
  const signOut = useSignOut();

  const select = useMutation({
    mutationFn: (p: { profile: WebAuthProfileDto; pin?: string }) => api.webAuth.selectProfile({ profileId: p.profile.id, pin: p.pin }),
    onSuccess: async (status) => {
      // The cache of the previous profile goes first, then the app shows.
      await applyProfileStatus(qc, status);
      profileChosen(remember);
      onCancel?.();
    },
    onError: () => setPin('')
  });

  const choose = (profile: WebAuthProfileDto) => {
    select.reset();
    setPin('');
    if (profile.hasPin) setChosen(profile);
    else select.mutate({ profile });
  };

  const submitPin = (e: FormEvent) => {
    e.preventDefault();
    if (chosen && pin.length >= PIN_MIN) select.mutate({ profile: chosen, pin });
  };

  const rememberBox = (
    <label htmlFor={rememberId} className="flex cursor-pointer items-center gap-2 text-sm text-fg-muted">
      <Checkbox id={rememberId} checked={remember} onCheckedChange={(v) => setRemember(v === true)} />
      {t('Remember this profile on this device')}
    </label>
  );

  if (chosen) {
    return (
      <AuthShell title={chosen.name} subtitle={t('Enter the PIN of this profile.')}>
        <form onSubmit={submitPin} className="flex flex-col gap-4">
          <div className="flex justify-center">
            <Avatar name={chosen.name} size="lg" />
          </div>
          <Input
            type="password"
            inputMode="numeric"
            autoComplete="off"
            autoFocus
            maxLength={PIN_MAX}
            value={pin}
            onChange={(e) => setPin(e.target.value.replace(/\D/g, ''))}
            aria-label={t('PIN')}
            aria-invalid={select.isError || undefined}
            className="text-center text-2xl tracking-[0.5em]"
            inputSize="lg"
          />
          {select.isError && <p className="text-center text-sm text-danger">{pinError(select.error)}</p>}
          {rememberBox}
          <div className="flex gap-2">
            <Button variant="ghost" size="lg" icon={<ArrowLeft />} onClick={() => setChosen(null)}>
              {t('Back')}
            </Button>
            <Button type="submit" size="lg" className="flex-1" loading={select.isPending} disabled={pin.length < PIN_MIN}>
              {t('Continue')}
            </Button>
          </div>
        </form>
      </AuthShell>
    );
  }

  return (
    <AuthShell
      wide
      title={t('Who is watching?')}
      footer={
        <div className="flex gap-2">
          {onCancel && (
            <Button variant="ghost" icon={<ArrowLeft />} onClick={onCancel}>
              {t('Back')}
            </Button>
          )}
          <Button variant="ghost" icon={<LogOut />} onClick={() => void signOut.signOut()}>
            {t('Sign out')}
          </Button>
        </div>
      }
    >
      <div className="flex flex-col gap-5">
        {profiles.isPending ? (
          <Skeleton className="h-28" />
        ) : profiles.isError ? (
          <p className="text-sm text-danger">{errorMessage(profiles.error)}</p>
        ) : (
          <ul className="grid grid-cols-2 gap-3 sm:grid-cols-3">
            {profiles.data.profiles.map((p) => (
              <li key={p.id}>
                <button
                  type="button"
                  onClick={() => choose(p)}
                  disabled={select.isPending}
                  className={cn(
                    'flex w-full flex-col items-center gap-2 rounded-2xl border border-transparent p-3 outline-none transition-colors',
                    'hover:border-border hover:bg-surface-2 focus-visible:ring-2 focus-visible:ring-ring',
                    p.id === profiles.data.activeId && 'border-border'
                  )}
                >
                  <Avatar name={p.isAdmin ? t('Administrator') : p.name} size="lg" />
                  <span className="flex max-w-full items-center gap-1 text-sm font-medium">
                    <span className="truncate">{p.isAdmin ? t('Administrator') : p.name}</span>
                    {p.hasPin && <Lock className="size-3.5 shrink-0 text-fg-muted" aria-label={t('With PIN')} />}
                  </span>
                </button>
              </li>
            ))}
          </ul>
        )}
        {select.isError && <p className="text-sm text-danger">{pinError(select.error)}</p>}
        {rememberBox}
      </div>
    </AuthShell>
  );
}

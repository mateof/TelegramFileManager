import type { ApiUserDto } from '@tfm/api-client';
import { Badge, Button, confirm, Dialog, DialogContent, EmptyState, Field, Input, Skeleton, Switch, toast } from '@tfm/ui';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { KeyRound, LogOut, Smartphone, Trash2, User, UserPlus, Users } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { queryKeys } from '@/lib/queryKeys';
import { SettingsGroup } from '../components/SettingRow';
import { MIN_WEB_PASSWORD } from '../model/configForm';

const usersKey = ['users'] as const;

function when(value?: string | null): string {
  return value ? new Date(value).toLocaleString() : t('Never');
}

function CreateUser() {
  const qc = useQueryClient();
  const [name, setName] = useState('');
  const [password, setPassword] = useState('');
  const create = useMutation({
    mutationFn: () => api.users.create({ name: name.trim(), password }),
    onSuccess: () => {
      setName('');
      setPassword('');
      toast.success(t('User created. It sees nothing until you give it permissions.'));
      void qc.invalidateQueries({ queryKey: usersKey });
    }
  });
  const short = password.length > 0 && password.length < MIN_WEB_PASSWORD;
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (name.trim() && password.length >= MIN_WEB_PASSWORD) create.mutate();
  };

  return (
    <form onSubmit={submit} className="flex flex-col gap-4 px-5 py-4" noValidate>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('Name')}>
          {({ id }) => <Input id={id} value={name} autoComplete="off" leading={<User />} onChange={(e) => setName(e.target.value)} />}
        </Field>
        <Field label={t('Password')} hint={t('At least {count} characters.', { count: MIN_WEB_PASSWORD })} error={short ? t('Use at least {count} characters', { count: MIN_WEB_PASSWORD }) : undefined}>
          {({ id, describedBy }) => (
            <Input id={id} type="password" autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} aria-describedby={describedBy} leading={<KeyRound />} />
          )}
        </Field>
      </div>
      {create.isError && <p className="text-sm text-danger">{errorMessage(create.error)}</p>}
      <div>
        <Button type="submit" icon={<UserPlus />} loading={create.isPending} disabled={!name.trim() || password.length < MIN_WEB_PASSWORD}>
          {t('Create user')}
        </Button>
      </div>
    </form>
  );
}

function PasswordDialog({ user, onClose }: { user: ApiUserDto; onClose: () => void }) {
  const [password, setPassword] = useState('');
  const save = useMutation({
    mutationFn: () => api.users.setPassword(user.id, password),
    onSuccess: () => {
      toast.success(t('Password changed. The web sessions of {name} have been closed.', { name: user.name }));
      onClose();
    }
  });
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent
        title={t('New password for {name}', { name: user.name })}
        description={t('Its apps stay signed in; sign them out below if needed.')}
        footer={
          <Button loading={save.isPending} disabled={password.length < MIN_WEB_PASSWORD} onClick={() => save.mutate()}>
            {t('Save')}
          </Button>
        }
      >
        <Field label={t('New password')} hint={t('At least {count} characters.', { count: MIN_WEB_PASSWORD })} error={save.isError ? errorMessage(save.error) : undefined}>
          {({ id, describedBy }) => (
            <Input id={id} type="password" autoComplete="new-password" autoFocus value={password} onChange={(e) => setPassword(e.target.value)} aria-describedby={describedBy} leading={<KeyRound />} />
          )}
        </Field>
      </DialogContent>
    </Dialog>
  );
}

function UserCard({ user }: { user: ApiUserDto }) {
  const qc = useQueryClient();
  const [passwordOpen, setPasswordOpen] = useState(false);
  const refresh = () => void qc.invalidateQueries({ queryKey: usersKey });
  const onError = (e: unknown) => toast.error(errorMessage(e));

  const toggle = useMutation({ mutationFn: (disabled: boolean) => api.users.update(user.id, { disabled }), onSuccess: refresh, onError });
  const signOut = useMutation({ mutationFn: (deviceId: string) => api.users.removeDevice(user.id, deviceId), onSuccess: refresh, onError });
  const remove = useMutation({
    mutationFn: () => api.users.remove(user.id),
    onSuccess: () => {
      toast.success(t('User deleted'));
      refresh();
    },
    onError
  });

  const askDelete = async () => {
    const ok = await confirm({
      title: t('Delete {name}?', { name: user.name }),
      description: t('Its progress in the library is deleted too, and its apps are signed out. It cannot be undone.'),
      confirmLabel: t('Delete'),
      destructive: true
    });
    if (ok) remove.mutate();
  };

  return (
    <div className="flex flex-col gap-3 border-t border-border px-5 py-4 first:border-t-0">
      <div className="flex flex-wrap items-center gap-3">
        <span className="flex size-9 items-center justify-center rounded-full bg-accent-soft text-accent">
          <User className="size-4" />
        </span>
        <div className="min-w-0 flex-1">
          <div className="flex items-center gap-2">
            <span className="truncate font-medium">{user.name}</span>
            {user.disabled && <Badge tone="warning">{t('Disabled')}</Badge>}
          </div>
          <p className="text-xs text-fg-muted">{t('Last sign-in: {date}', { date: when(user.lastLoginUtc) })}</p>
        </div>
        <Switch
          checked={!user.disabled}
          onCheckedChange={(enabled) => toggle.mutate(!enabled)}
          disabled={toggle.isPending}
          aria-label={t('Enabled {name}', { name: user.name })}
        />
        <Button variant="secondary" size="sm" icon={<KeyRound />} onClick={() => setPasswordOpen(true)}>
          {t('Password')}
        </Button>
        <Button variant="ghost" size="sm" icon={<Trash2 />} loading={remove.isPending} onClick={() => void askDelete()} aria-label={t('Delete {name}', { name: user.name })} />
      </div>
      {user.devices.length > 0 && (
        <ul className="flex flex-col gap-1.5 pl-12">
          {user.devices.map((d) => (
            <li key={d.id} className="flex items-center gap-2 text-sm">
              <Smartphone className="size-4 text-fg-subtle" />
              <span className="min-w-0 flex-1 truncate">{d.name}</span>
              <span className="text-xs text-fg-muted">{t('Used: {date}', { date: when(d.lastUsedUtc) })}</span>
              <Button variant="ghost" size="sm" icon={<LogOut />} loading={signOut.isPending && signOut.variables === d.id} onClick={() => signOut.mutate(d.id)}>
                {t('Sign out')}
              </Button>
            </li>
          ))}
        </ul>
      )}
      {passwordOpen && <PasswordDialog user={user} onClose={() => setPasswordOpen(false)} />}
    </div>
  );
}

/**
 * The users of the server (administrator only). Each one has its own password
 * and progress; by default it sees nothing.
 */
export function UsersSection() {
  const status = useQuery({ queryKey: queryKeys.webAuthStatus, queryFn: ({ signal }) => api.webAuth.status(signal), staleTime: Infinity });
  const passwordSet = status.data?.passwordSet ?? false;
  const users = useQuery({ queryKey: usersKey, queryFn: ({ signal }) => api.users.list(signal), enabled: passwordSet });

  if (status.isPending) return <Skeleton className="h-40" />;
  if (!passwordSet) {
    return (
      <SettingsGroup title={t('Users')} icon={<Users />}>
        <p className="px-5 py-4 text-sm text-fg-muted">{t('Set a web password (Web security) before creating users.')}</p>
      </SettingsGroup>
    );
  }

  return (
    <>
      <SettingsGroup title={t('Users')} icon={<Users />}>
        <p className="px-5 pt-4 text-sm text-fg-muted">
          {t('Each user signs in with its own name and password and keeps its own progress. A new user sees nothing until you give it permissions.')}
        </p>
        {users.isPending ? (
          <div className="p-5">
            <Skeleton className="h-16" />
          </div>
        ) : users.isError ? (
          <p className="px-5 py-4 text-sm text-danger">{errorMessage(users.error)}</p>
        ) : users.data.length === 0 ? (
          <EmptyState icon={<Users />} title={t('No users yet')} description={t('Only you (the administrator) can sign in.')} />
        ) : (
          <div className="mt-2">
            {users.data.map((u) => (
              <UserCard key={u.id} user={u} />
            ))}
          </div>
        )}
      </SettingsGroup>
      <SettingsGroup title={t('New user')} icon={<UserPlus />}>
        <CreateUser />
      </SettingsGroup>
      <p className="text-xs text-fg-muted">
        {t('The local network rule and the server API key always enter as the administrator: do not enable that rule where restricted users are.')}
      </p>
    </>
  );
}

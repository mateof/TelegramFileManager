import type { ApiUserDto } from '@tfm/api-client';
import { Avatar, Badge, Button, Checkbox, confirm, Dialog, DialogContent, EmptyState, Field, Input, Select, Skeleton, Switch, toast } from '@tfm/ui';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Clapperboard, Download, KeyRound, Lock, LogOut, Search, ShieldAlert, ShieldCheck, Smartphone, Trash2, User, UserPlus, Users, UsersRound } from 'lucide-react';
import { useMemo, useState, type FormEvent } from 'react';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { queryKeys } from '@/lib/queryKeys';
import { useChannels } from '@/shell/useChannels';
import { SettingsGroup } from '../components/SettingRow';
import { MIN_WEB_PASSWORD } from '../model/configForm';

const usersKey = ['users'] as const;
const adminPinKey = ['users', 'default', 'pin'] as const;
const PIN_MIN = 4;
const PIN_MAX = 8;

const isPin = (pin: string) => pin.length >= PIN_MIN && pin.length <= PIN_MAX;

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

/** Sets or removes the PIN of a profile, or of the administrator (`default`). */
function PinDialog({ id, name, hasPin, onClose }: { id: string; name: string; hasPin: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [pin, setPin] = useState('');
  const save = useMutation({
    mutationFn: (value: string | null) => api.users.setPin(id, value),
    onSuccess: (res) => {
      toast.success(res.hasPin ? t('PIN saved') : t('PIN removed'));
      void qc.invalidateQueries({ queryKey: usersKey });
      onClose();
    }
  });
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent
        title={t('PIN of {name}', { name })}
        description={t('Asked when switching to this profile. Only digits, {min} to {max}.', { min: PIN_MIN, max: PIN_MAX })}
        footer={
          <>
            {hasPin && (
              <Button variant="ghost" loading={save.isPending && save.variables === null} onClick={() => save.mutate(null)}>
                {t('Remove PIN')}
              </Button>
            )}
            <Button loading={save.isPending && save.variables !== null} disabled={!isPin(pin)} onClick={() => save.mutate(pin)}>
              {t('Save')}
            </Button>
          </>
        }
      >
        <Field label={hasPin ? t('New PIN') : t('PIN')} error={save.isError ? errorMessage(save.error) : undefined}>
          {({ id: inputId }) => (
            <Input
              id={inputId}
              type="password"
              inputMode="numeric"
              autoComplete="off"
              autoFocus
              maxLength={PIN_MAX}
              value={pin}
              onChange={(e) => setPin(e.target.value.replace(/\D/g, ''))}
              leading={<Lock />}
            />
          )}
        </Field>
      </DialogContent>
    </Dialog>
  );
}

function CreateProfile() {
  const qc = useQueryClient();
  const [name, setName] = useState('');
  const [pin, setPin] = useState('');
  const create = useMutation({
    mutationFn: () => api.users.createProfile({ name: name.trim(), pin: pin || null }),
    onSuccess: () => {
      setName('');
      setPin('');
      toast.success(t('Profile created. It sees nothing until you give it permissions.'));
      void qc.invalidateQueries({ queryKey: usersKey });
    }
  });
  const badPin = pin.length > 0 && !isPin(pin);
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (name.trim() && !badPin) create.mutate();
  };
  return (
    <form onSubmit={submit} className="flex flex-col gap-4 px-5 py-4" noValidate>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('Name')}>
          {({ id }) => <Input id={id} value={name} autoComplete="off" leading={<User />} onChange={(e) => setName(e.target.value)} />}
        </Field>
        <Field label={t('PIN (optional)')} hint={t('{min} to {max} digits.', { min: PIN_MIN, max: PIN_MAX })} error={badPin ? t('{min} to {max} digits.', { min: PIN_MIN, max: PIN_MAX }) : undefined}>
          {({ id, describedBy }) => (
            <Input
              id={id}
              type="password"
              inputMode="numeric"
              autoComplete="off"
              maxLength={PIN_MAX}
              value={pin}
              onChange={(e) => setPin(e.target.value.replace(/\D/g, ''))}
              aria-describedby={describedBy}
              leading={<Lock />}
            />
          )}
        </Field>
      </div>
      {create.isError && <p className="text-sm text-danger">{errorMessage(create.error)}</p>}
      <div>
        <Button type="submit" icon={<UserPlus />} loading={create.isPending} disabled={!name.trim() || badPin}>
          {t('Create profile')}
        </Button>
      </div>
    </form>
  );
}

/** The PIN asked to go back to the administrator from a profile. */
function AdminPinRow({ hasProfiles }: { hasProfiles: boolean }) {
  const qc = useQueryClient();
  const pin = useQuery({ queryKey: adminPinKey, queryFn: ({ signal }) => api.users.adminPin(signal) });
  const [open, setOpen] = useState(false);
  const hasPin = pin.data?.hasPin === true;
  return (
    <div className="flex flex-wrap items-center gap-3 px-5 py-4">
      <span className="flex size-9 items-center justify-center rounded-full bg-accent-soft text-accent">
        <ShieldCheck className="size-4" />
      </span>
      <div className="min-w-0 flex-1">
        <div className="flex items-center gap-2">
          <span className="font-medium">{t('Administrator')}</span>
          {hasPin ? <Badge tone="success">{t('With PIN')}</Badge> : <Badge tone="neutral">{t('No PIN')}</Badge>}
        </div>
        <p className="text-xs text-fg-muted">{t('Asked when going back to the administrator from a profile.')}</p>
        {hasProfiles && pin.isSuccess && !hasPin && (
          <p className="mt-1 flex items-center gap-1 text-xs text-warning">
            <ShieldAlert className="size-3.5" />
            {t('Without a PIN, anyone using a profile can switch to the administrator and see everything.')}
          </p>
        )}
      </div>
      <Button variant="secondary" size="sm" icon={<Lock />} onClick={() => setOpen(true)}>
        {t('PIN')}
      </Button>
      {open && (
        <PinDialog
          id="default"
          name={t('Administrator')}
          hasPin={hasPin}
          onClose={() => {
            setOpen(false);
            void qc.invalidateQueries({ queryKey: adminPinKey });
          }}
        />
      )}
    </div>
  );
}

const AGES = ['none', '0', '7', '12', '16', '18'] as const;

/** One-line summary of what a user may see. */
function permissionsSummary(user: ApiUserDto): string {
  const p = user.permissions;
  const parts: string[] = [];
  if (p.sections.includes('library'))
    parts.push(p.maxAge == null ? t('Library') : p.maxAge === 0 ? t('Library (all ages)') : t('Library (up to {age})', { age: p.maxAge }));
  if (p.allChannels) parts.push(t('All channels'));
  else if (p.channels.length > 0) parts.push(t('{count} channels', { count: p.channels.length }));
  if (p.canDownload && parts.length > 0) parts.push(t('Downloads'));
  return parts.length ? parts.join(' · ') : t('No access');
}

function PermissionsDialog({ user, onClose }: { user: ApiUserDto; onClose: () => void }) {
  const qc = useQueryClient();
  const channels = useChannels();
  const [library, setLibrary] = useState(user.permissions.sections.includes('library'));
  const [maxAge, setMaxAge] = useState<string>(user.permissions.maxAge == null ? 'none' : String(user.permissions.maxAge));
  const [canDownload, setCanDownload] = useState(user.permissions.canDownload === true);
  const [allChannels, setAllChannels] = useState(user.permissions.allChannels === true);
  const [selected, setSelected] = useState<Set<number>>(() => new Set(user.permissions.channels));
  const [filter, setFilter] = useState('');
  const list = useMemo(() => {
    const q = filter.trim().toLowerCase();
    return (channels.data ?? []).filter((c) => !q || c.name.toLowerCase().includes(q));
  }, [channels.data, filter]);

  const save = useMutation({
    mutationFn: () =>
      api.users.setPermissions(user.id, {
        sections: library ? ['library'] : [],
        channels: [...selected],
        allChannels,
        maxAge: maxAge === 'none' ? null : Number(maxAge),
        canDownload
      }),
    onSuccess: () => {
      toast.success(t('Permissions saved'));
      void qc.invalidateQueries({ queryKey: usersKey });
      onClose();
    }
  });
  const toggle = (id: number, on: boolean) =>
    setSelected((s) => {
      const next = new Set(s);
      if (on) next.add(id);
      else next.delete(id);
      return next;
    });

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent
        size="lg"
        title={t('What {name} may see', { name: user.name })}
        description={t('Nothing is open by default. Its apps and browsers get the change on their next request.')}
        footer={
          <Button loading={save.isPending} onClick={() => save.mutate()}>
            {t('Save')}
          </Button>
        }
      >
        <div className="flex flex-col gap-5">
          <div className="flex flex-col gap-3 rounded-xl border border-border p-4">
            <div className="flex items-center gap-3">
              <Clapperboard className="size-5 text-fg-muted" />
              <div className="min-w-0 flex-1">
                <p className="text-sm font-medium">{t('Movies and series')}</p>
                <p className="text-xs text-fg-muted">{t('The library, its own progress, and playing the files of its titles (whatever their channel).')}</p>
              </div>
              <Switch checked={library} onCheckedChange={setLibrary} aria-label={t('Movies and series')} />
            </div>
            {library && (
              <Field label={t('Highest age')} hint={t('Titles whose age rating is not known are not shown when there is a limit. You can set it by hand in each title.')}>
                {({ id }) => (
                  <Select
                    id={id}
                    value={maxAge}
                    onValueChange={setMaxAge}
                    options={AGES.map((a) => ({
                      value: a,
                      label: a === 'none' ? t('No limit') : a === '0' ? t('All ages only') : t('Up to {age}', { age: a })
                    }))}
                    className="w-56"
                  />
                )}
              </Field>
            )}
          </div>
          <div className="flex items-center gap-3 rounded-xl border border-border p-4">
            <Download className="size-5 text-fg-muted" />
            <div className="min-w-0 flex-1">
              <p className="text-sm font-medium">{t('Downloads')}</p>
              <p className="text-xs text-fg-muted">{t('It may save the files it can play, and keep movies and episodes in its apps to watch offline.')}</p>
            </div>
            <Switch checked={canDownload} onCheckedChange={setCanDownload} aria-label={t('Downloads')} />
          </div>
          <div className="flex flex-col gap-2">
            <p className="text-sm font-medium">
              {t('Channels')} <span className="text-fg-muted">({selected.size})</span>
            </p>
            <p className="text-xs text-fg-muted">{t('It may browse and play the files of these channels, without changing anything.')}</p>
            <label className="flex items-center justify-between gap-3 rounded-xl border border-border px-3 py-2 text-sm">
              <span className="min-w-0">
                <span className="block font-medium">{t('All channels')}</span>
                <span className="block text-xs text-fg-muted">{t('Also the ones added later. Hidden channels only if you tick them below.')}</span>
              </span>
              <Switch checked={allChannels} onCheckedChange={setAllChannels} aria-label={t('All channels')} />
            </label>
            <Input value={filter} onChange={(e) => setFilter(e.target.value)} placeholder={t('Filter channels')} aria-label={t('Filter channels')} leading={<Search />} />
            <div className="max-h-72 overflow-y-auto rounded-xl border border-border">
              {channels.isPending ? (
                <div className="p-3">
                  <Skeleton className="h-8" />
                </div>
              ) : (
                list.map((c) => (
                  <label key={c.id} className="flex cursor-pointer items-center gap-3 border-t border-border px-3 py-2 first:border-t-0 hover:bg-surface-2">
                    <Checkbox checked={selected.has(c.id)} onCheckedChange={(v) => toggle(c.id, v === true)} aria-label={c.name} />
                    <Avatar src={c.imageUrl} name={c.name} size="xs" square className="rounded-md" />
                    <span className="min-w-0 flex-1 truncate text-sm">{c.name}</span>
                  </label>
                ))
              )}
            </div>
          </div>
          {save.isError && <p className="text-sm text-danger">{errorMessage(save.error)}</p>}
        </div>
      </DialogContent>
    </Dialog>
  );
}

function UserCard({ user }: { user: ApiUserDto }) {
  const qc = useQueryClient();
  const [passwordOpen, setPasswordOpen] = useState(false);
  const [pinOpen, setPinOpen] = useState(false);
  const [permissionsOpen, setPermissionsOpen] = useState(false);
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
      description: user.isProfile
        ? t('Its progress in the library is deleted too. The apps using it will have to choose another profile. It cannot be undone.')
        : t('Its progress in the library is deleted too, and its apps are signed out. It cannot be undone.'),
      confirmLabel: t('Delete'),
      destructive: true
    });
    if (ok) remove.mutate();
  };

  return (
    <div className="flex flex-col gap-3 border-t border-border px-5 py-4 first:border-t-0">
      <div className="flex flex-wrap items-center gap-3">
        {user.isProfile ? (
          <Avatar name={user.name} size="md" />
        ) : (
          <span className="flex size-9 items-center justify-center rounded-full bg-accent-soft text-accent">
            <User className="size-4" />
          </span>
        )}
        <div className="min-w-0 flex-1">
          <div className="flex items-center gap-2">
            <span className="truncate font-medium">{user.name}</span>
            {user.isProfile && user.hasPin && <Lock className="size-3.5 text-fg-muted" aria-label={t('With PIN')} />}
            {user.disabled && <Badge tone="warning">{t('Disabled')}</Badge>}
          </div>
          <p className="text-xs text-fg-muted">{permissionsSummary(user)}</p>
          {!user.isProfile && <p className="text-xs text-fg-subtle">{t('Last sign-in: {date}', { date: when(user.lastLoginUtc) })}</p>}
        </div>
        <Switch
          checked={!user.disabled}
          onCheckedChange={(enabled) => toggle.mutate(!enabled)}
          disabled={toggle.isPending}
          aria-label={t('Enabled {name}', { name: user.name })}
        />
        <Button variant="secondary" size="sm" icon={<ShieldCheck />} onClick={() => setPermissionsOpen(true)}>
          {t('Permissions')}
        </Button>
        {user.isProfile ? (
          <Button variant="secondary" size="sm" icon={<Lock />} onClick={() => setPinOpen(true)}>
            {t('PIN')}
          </Button>
        ) : (
          <Button variant="secondary" size="sm" icon={<KeyRound />} onClick={() => setPasswordOpen(true)}>
            {t('Password')}
          </Button>
        )}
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
      {pinOpen && <PinDialog id={user.id} name={user.name} hasPin={user.hasPin === true} onClose={() => setPinOpen(false)} />}
      {permissionsOpen && <PermissionsDialog user={user} onClose={() => setPermissionsOpen(false)} />}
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

  const people = users.data?.filter((u) => !u.isProfile) ?? [];
  const profiles = users.data?.filter((u) => u.isProfile) ?? [];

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
        ) : people.length === 0 ? (
          <EmptyState icon={<Users />} title={t('No users yet')} description={t('Only you (the administrator) can sign in.')} />
        ) : (
          <div className="mt-2">
            {people.map((u) => (
              <UserCard key={u.id} user={u} />
            ))}
          </div>
        )}
      </SettingsGroup>
      <SettingsGroup title={t('New user')} icon={<UserPlus />}>
        <CreateUser />
      </SettingsGroup>
      <SettingsGroup title={t('Profiles')} icon={<UsersRound />}>
        <p className="px-5 pt-4 text-sm text-fg-muted">
          {t('Profiles of your administrator account, for example one for each child: no password, chosen in "Who is watching?" after signing in, each with its own permissions, progress and an optional PIN.')}
        </p>
        <div className="mt-2">
          <AdminPinRow hasProfiles={profiles.length > 0} />
          {profiles.map((u) => (
            <UserCard key={u.id} user={u} />
          ))}
        </div>
      </SettingsGroup>
      <SettingsGroup title={t('New profile')} icon={<UserPlus />}>
        <CreateProfile />
      </SettingsGroup>
      <p className="text-xs text-fg-muted">
        {t('The local network rule and the server API key always enter as the administrator: do not enable that rule where restricted users are.')}
      </p>
    </>
  );
}

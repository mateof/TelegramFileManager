import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ConfirmHost } from '@tfm/ui';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { WebLoginScreen } from '@/auth/WebAuthScreens';
import { UsersSection } from './UsersSection';

function envelope(data: unknown, status = 200) {
  return new Response(JSON.stringify({ success: status < 400, data, error: status < 400 ? null : { code: 'x', message: 'x' } }), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

const ana = {
  id: 'u1',
  name: 'Ana',
  disabled: false,
  createdUtc: '2026-12-01T10:00:00Z',
  lastLoginUtc: null,
  devices: [{ id: 'd1', name: 'Fire TV', createdUtc: '2026-12-01T10:00:00Z', lastUsedUtc: null, current: false }],
  permissions: { sections: [], channels: [], maxAge: null }
};

interface Call {
  path: string;
  method: string;
  body: Record<string, unknown> | null;
}

function mockServer(passwordSet = true) {
  const calls: Call[] = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url;
    const path = url.replace(/^https?:\/\/[^/]+/, '').split('?')[0];
    const method = init?.method ?? 'GET';
    calls.push({ path, method, body: init?.body ? (JSON.parse(String(init.body)) as Record<string, unknown>) : null });
    if (path === '/api/v1/web-auth/status') return envelope({ passwordSet, authenticated: true, lanBypassEnabled: false, lanBypassActive: false });
    if (path === '/api/v1/users' && method === 'GET') return envelope([ana]);
    if (path === '/api/v1/users' && method === 'POST') return envelope({ ...ana, id: 'u2', name: 'Luis', devices: [] });
    if (path === '/api/v1/channels')
      return new Response(
        JSON.stringify({ success: true, data: [{ id: 9, name: 'Pelis', isOwner: true, isFavorite: false, hasDatabase: true, type: 'channel' }], page: { hasNext: false } }),
        { status: 200, headers: { 'Content-Type': 'application/json' } }
      );
    if (path.startsWith('/api/v1/users/')) return envelope(ana);
    if (path === '/api/v1/web-auth/login') return envelope(null);
    return envelope(null, 404);
  });
  return calls;
}

function renderWith(node: React.ReactNode) {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter>{node}</MemoryRouter>
      <ConfirmHost />
    </QueryClientProvider>
  );
  return userEvent.setup();
}

afterEach(() => vi.restoreAllMocks());

describe('users', { timeout: 30_000 }, () => {
  it('lists the users with their apps and creates one', async () => {
    const calls = mockServer();
    const user = renderWith(<UsersSection />);
    expect(await screen.findByText('Ana')).toBeInTheDocument();
    expect(screen.getByText('Fire TV')).toBeInTheDocument();

    await user.type(screen.getAllByLabelText('Name')[0], 'Luis');
    await user.type(screen.getByLabelText('Password'), 'contraseña-luis');
    await user.click(screen.getByRole('button', { name: 'Create user' }));
    await waitFor(() => expect(calls.some((c) => c.method === 'POST' && c.path === '/api/v1/users')).toBe(true));
    expect(calls.find((c) => c.method === 'POST')!.body).toEqual({ name: 'Luis', password: 'contraseña-luis' });
  });

  it('signs an app out and disables a user', async () => {
    const calls = mockServer();
    const user = renderWith(<UsersSection />);
    await user.click(await screen.findByRole('button', { name: 'Sign out' }));
    await waitFor(() => expect(calls.some((c) => c.method === 'DELETE' && c.path === '/api/v1/users/u1/devices/d1')).toBe(true));
    await user.click(screen.getByRole('switch', { name: 'Enabled Ana' }));
    await waitFor(() => expect(calls.find((c) => c.method === 'PATCH')?.body).toEqual({ disabled: true }));
  });

  it('keeps the profiles apart, creates one with a PIN and warns while the administrator has none', async () => {
    const leo = { ...ana, id: 'p1', name: 'Leo', isProfile: true, hasPin: false, devices: [] };
    const posts: Array<{ path: string; body: unknown }> = [];
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url;
      const path = url.replace(/^https?:\/\/[^/]+/, '').split('?')[0];
      const method = init?.method ?? 'GET';
      if (method !== 'GET') posts.push({ path, body: init?.body ? JSON.parse(String(init.body)) : null });
      if (path === '/api/v1/web-auth/status') return envelope({ passwordSet: true, authenticated: true, lanBypassEnabled: false, lanBypassActive: false });
      if (path === '/api/v1/users' && method === 'GET') return envelope([ana, leo]);
      if (path === '/api/v1/users/default/pin') return envelope({ hasPin: false });
      if (path === '/api/v1/users/profiles') return envelope({ ...leo, id: 'p2', name: 'Mia', hasPin: true });
      return envelope(null);
    });
    const user = renderWith(<UsersSection />);

    expect(await screen.findByText('Leo')).toBeInTheDocument();
    expect(await screen.findByText('Without a PIN, anyone using a profile can switch to the administrator and see everything.')).toBeInTheDocument();
    // A profile has a PIN, not a password, and no last sign-in.
    expect(screen.getAllByRole('button', { name: 'Password' })).toHaveLength(1);

    await user.type(screen.getAllByLabelText('Name')[1], 'Mia');
    await user.type(screen.getByLabelText('PIN (optional)'), '12a34');
    await user.click(screen.getByRole('button', { name: 'Create profile' }));
    await waitFor(() => expect(posts).toContainEqual({ path: '/api/v1/users/profiles', body: { name: 'Mia', pin: '1234' } }));
  });

  it('asks for a web password first', async () => {
    mockServer(false);
    renderWith(<UsersSection />);
    expect(await screen.findByText('Set a web password (Web security) before creating users.')).toBeInTheDocument();
  });

  it('signs a user in with its name, and the administrator without one', async () => {
    const calls = mockServer();
    const user = renderWith(<WebLoginScreen />);
    await user.type(screen.getByLabelText('User'), 'Ana');
    await user.type(screen.getByLabelText('Password'), 'contraseña-ana');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    await waitFor(() => expect(calls.find((c) => c.path === '/api/v1/web-auth/login')?.body).toMatchObject({ username: 'Ana', password: 'contraseña-ana' }));

    await user.clear(screen.getByLabelText('User'));
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    await waitFor(() => expect(calls.filter((c) => c.path === '/api/v1/web-auth/login').at(-1)?.body).not.toHaveProperty('username'));
  });

  it('gives the library with an age limit, some channels, all channels and downloads', async () => {
    const calls = mockServer();
    const user = renderWith(<UsersSection />);
    expect(await screen.findByText('No access')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Permissions' }));
    await user.click(await screen.findByRole('switch', { name: 'Movies and series' }));
    await user.click(await screen.findByRole('checkbox', { name: 'Pelis' }));
    await user.click(screen.getByRole('switch', { name: 'Downloads' }));
    await user.click(screen.getByRole('switch', { name: 'All channels' }));
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() =>
      expect(calls.find((c) => c.method === 'PUT' && c.path === '/api/v1/users/u1/permissions')?.body).toEqual({ sections: ['library'], channels: [9], allChannels: true, maxAge: null, canDownload: true })
    );
  });
});


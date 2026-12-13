import { ConfirmHost } from '@tfm/ui';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { WebAuthGate } from './gates';
import { useSignOut } from './useSignOut';
import { useTelegramSignOut } from './useTelegramSignOut';

function envelope(data: unknown) {
  return new Response(JSON.stringify({ success: true, data, error: null }), { status: 200, headers: { 'Content-Type': 'application/json' } });
}

/** A server with a session until it is asked to close it. */
function mockServer() {
  let signedIn = true;
  const logouts = vi.fn();
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url;
    const path = url.replace(/^https?:\/\/[^/]+/, '').split('?')[0];
    if (path === '/api/v1/web-auth/logout' && init?.method === 'POST') {
      signedIn = false;
      logouts();
      return envelope(null);
    }
    if (path === '/api/v1/web-auth/status') return envelope({ passwordSet: true, authenticated: signedIn, lanBypassEnabled: false, lanBypassActive: false });
    return envelope(null);
  });
  return logouts;
}

function SignOutButton() {
  const { signOut } = useSignOut();
  return (
    <button type="button" onClick={() => void signOut()}>
      leave
    </button>
  );
}

function renderApp() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={qc}>
      <WebAuthGate>
        <SignOutButton />
      </WebAuthGate>
      <ConfirmHost />
    </QueryClientProvider>
  );
}

afterEach(() => vi.restoreAllMocks());

describe('signing out', () => {
  it('asks first and then goes back to the login screen', async () => {
    const user = userEvent.setup();
    const logouts = mockServer();
    renderApp();

    await user.click(await screen.findByRole('button', { name: 'leave' }));
    expect(await screen.findByRole('alertdialog')).toHaveTextContent('Sign out?');
    await user.click(screen.getByRole('button', { name: 'Sign out' }));

    expect(await screen.findByText('Welcome back')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'leave' })).not.toBeInTheDocument();
    expect(logouts).toHaveBeenCalledTimes(1);
  });

  it('stays signed in when the warning is cancelled', async () => {
    const user = userEvent.setup();
    const logouts = mockServer();
    renderApp();

    await user.click(await screen.findByRole('button', { name: 'leave' }));
    await user.click(await screen.findByRole('button', { name: 'Cancel' }));

    expect(screen.getByRole('button', { name: 'leave' })).toBeInTheDocument();
    expect(logouts).not.toHaveBeenCalled();
  });
});

function TelegramSignOutButton() {
  const { signOut } = useTelegramSignOut();
  return (
    <button type="button" onClick={() => void signOut()}>
      telegram
    </button>
  );
}

describe('signing out of Telegram', () => {
  it('warns first and then closes the Telegram session of the server', async () => {
    const user = userEvent.setup();
    const calls: string[] = [];
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url;
      calls.push(`${init?.method ?? 'GET'} ${url.replace(/^https?:\/\/[^/]+/, '')}`);
      return envelope(null);
    });
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={qc}>
        <TelegramSignOutButton />
        <ConfirmHost />
      </QueryClientProvider>
    );

    await user.click(screen.getByRole('button', { name: 'telegram' }));
    expect(await screen.findByRole('alertdialog')).toHaveTextContent('Sign out of Telegram?');
    expect(calls).not.toContain('POST /api/v1/auth/logout');
    await user.click(screen.getByRole('button', { name: 'Sign out of Telegram' }));

    await vi.waitFor(() => expect(calls).toContain('POST /api/v1/auth/logout'));
  });
});

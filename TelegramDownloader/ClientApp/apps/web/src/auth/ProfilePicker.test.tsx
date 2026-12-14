import { ConfirmHost } from '@tfm/ui';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { WebAuthGate } from './gates';
import { needsProfileChoice, profileChosen } from './profileChoice';

function envelope(data: unknown, status = 200, code = 'x') {
  return new Response(JSON.stringify({ success: status < 400, data, error: status < 400 ? null : { code, message: code } }), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

const PROFILES = [
  { id: 'default', name: 'admin', isAdmin: true, hasPin: true },
  { id: 'leo', name: 'Leo', isAdmin: false, hasPin: false },
  { id: 'ana', name: 'Ana', isAdmin: false, hasPin: true }
];

/** The administrator's account with three profiles; the PIN of Ana is 1234 and the administrator's 9876. */
function mockServer(active: string | null = 'default') {
  let profileId = active;
  const selects: Array<Record<string, unknown>> = [];
  const status = () => ({
    passwordSet: true,
    authenticated: true,
    lanBypassEnabled: false,
    lanBypassActive: false,
    hasProfiles: true,
    profileId,
    user:
      profileId === 'default'
        ? { id: 'default', name: 'admin', isAdmin: true }
        : { id: profileId, name: profileId === 'leo' ? 'Leo' : 'Ana', isAdmin: false, isProfile: true, permissions: { sections: ['library'], channels: [], allChannels: false, maxAge: 7, canDownload: false } }
  });
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url;
    const path = url.replace(/^https?:\/\/[^/]+/, '').split('?')[0];
    if (path === '/api/v1/web-auth/status') return envelope(status());
    if (path === '/api/v1/web-auth/profiles') return envelope({ profiles: PROFILES, activeId: profileId });
    if (path === '/api/v1/web-auth/profile') {
      const body = JSON.parse(String(init?.body)) as { profileId: string; pin?: string };
      selects.push(body);
      const pins: Record<string, string> = { default: '9876', ana: '1234' };
      if (pins[body.profileId] && pins[body.profileId] !== body.pin) return envelope(null, 401, 'invalid_pin');
      profileId = body.profileId;
      return envelope(status());
    }
    return envelope(null);
  });
  return selects;
}

function renderGate() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={qc}>
      <WebAuthGate>
        <p>the app</p>
      </WebAuthGate>
      <ConfirmHost />
    </QueryClientProvider>
  );
}

beforeEach(() => {
  localStorage.clear();
  sessionStorage.clear();
});
afterEach(() => vi.restoreAllMocks());

describe('choosing a profile', () => {
  it('is asked when the account has profiles and none was remembered', () => {
    expect(needsProfileChoice({ hasProfiles: false, profileId: 'default' })).toBe(false);
    expect(needsProfileChoice({ hasProfiles: true, profileId: 'default' })).toBe(true);
    profileChosen(false);
    expect(needsProfileChoice({ hasProfiles: true, profileId: 'default' })).toBe(false);
    sessionStorage.clear();
    expect(needsProfileChoice({ hasProfiles: true, profileId: 'default' })).toBe(true); // next time it asks again
    profileChosen(true);
    sessionStorage.clear();
    expect(needsProfileChoice({ hasProfiles: true, profileId: 'default' })).toBe(false); // remembered
    expect(needsProfileChoice({ hasProfiles: true, profileId: null })).toBe(true); // an app whose profile was deleted
  });

  it('goes straight in with a profile without PIN', async () => {
    const user = userEvent.setup();
    const selects = mockServer();
    renderGate();

    expect(await screen.findByText('Who is watching?')).toBeInTheDocument();
    await user.click(await screen.findByRole('button', { name: /Leo/ }));

    expect(await screen.findByText('the app')).toBeInTheDocument();
    expect(selects).toEqual([{ profileId: 'leo' }]);
    expect(localStorage.getItem('tfm.profile.remember')).toBeNull();
  });

  it('asks for the PIN, says when it is wrong, and remembers the profile when ticked', async () => {
    const user = userEvent.setup();
    mockServer();
    renderGate();

    await user.click(await screen.findByRole('button', { name: /Ana/ }));
    await user.type(screen.getByLabelText('PIN'), '0000');
    await user.click(screen.getByRole('button', { name: 'Continue' }));
    expect(await screen.findByText('Wrong PIN')).toBeInTheDocument();

    await user.click(screen.getByRole('checkbox', { name: 'Remember this profile on this device' }));
    await user.type(screen.getByLabelText('PIN'), '1234');
    await user.click(screen.getByRole('button', { name: 'Continue' }));

    expect(await screen.findByText('the app')).toBeInTheDocument();
    expect(localStorage.getItem('tfm.profile.remember')).toBe('1');
  });

  it('goes in with the PIN of the profile already in use', async () => {
    // The administrator chooses itself: the server gives the same status back.
    const user = userEvent.setup();
    mockServer('default');
    renderGate();

    await user.click(await screen.findByRole('button', { name: /Administrator/ }));
    await user.type(screen.getByLabelText('PIN'), '9876');
    await user.click(screen.getByRole('button', { name: 'Continue' }));

    expect(await screen.findByText('the app')).toBeInTheDocument();
  });

  it('does not ask again when the profile was remembered', async () => {
    profileChosen(true);
    sessionStorage.clear();
    mockServer('leo');
    renderGate();
    expect(await screen.findByText('the app')).toBeInTheDocument();
    expect(screen.queryByText('Who is watching?')).not.toBeInTheDocument();
  });
});

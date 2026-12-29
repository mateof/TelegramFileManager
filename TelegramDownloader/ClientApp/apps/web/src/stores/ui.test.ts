import { beforeEach, describe, expect, it, vi } from 'vitest';

async function load(saved: Record<string, unknown> | null) {
  localStorage.removeItem('tfm.web.ui');
  if (saved) localStorage.setItem('tfm.web.ui', JSON.stringify({ state: saved, version: 0 }));
  vi.resetModules();
  const { useUi } = await import('./ui');
  return useUi.getState();
}

beforeEach(() => localStorage.removeItem('tfm.web.ui'));

describe('saved channel refresh interval', () => {
  it('is 60 minutes in a browser with nothing saved', async () => {
    expect((await load(null)).channelRefreshMinutes).toBe(60);
  });

  it('is 60 minutes for preferences saved before it existed, which are kept', async () => {
    const state = await load({ channelTab: 'mine' });
    expect(state.channelRefreshMinutes).toBe(60);
    expect(state.channelTab).toBe('mine');
  });

  it.each([7, -15, '15', null, 'often'])('goes back to 60 when the saved value is %j', async (value) => {
    expect((await load({ channelRefreshMinutes: value })).channelRefreshMinutes).toBe(60);
  });

  it.each([0, 15, 360])('keeps the valid value %i', async (value) => {
    expect((await load({ channelRefreshMinutes: value })).channelRefreshMinutes).toBe(value);
  });
});

import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, renderHook } from '@testing-library/react';
import { toast } from '@tfm/ui';
import type { ReactNode } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { useUi, type ChannelRefreshMinutes } from '@/stores/ui';
import { channel, channelsServer } from '@/test/channelsServer';
import { useChannelAutoRefresh } from './useChannelAutoRefresh';
import { useChannels, useToggleFavourite } from './useChannels';

const MINUTE = 60_000;
let visibility: DocumentVisibilityState;

beforeEach(() => {
  vi.useFakeTimers();
  vi.setSystemTime(new Date('2026-01-01T10:00:00Z'));
  visibility = 'visible';
  vi.spyOn(document, 'visibilityState', 'get').mockImplementation(() => visibility);
  useUi.setState({ channelRefreshMinutes: 60 });
});

afterEach(() => vi.useRealTimers());

const pass = (minutes: number) => act(() => vi.advanceTimersByTimeAsync(minutes * MINUTE));
const skipClock = (minutes: number) => vi.setSystemTime(Date.now() + minutes * MINUTE);

async function fire(target: EventTarget, type: string) {
  target.dispatchEvent(new Event(type));
  await act(() => vi.advanceTimersByTimeAsync(10));
}

async function start(minutes: ChannelRefreshMinutes = 60) {
  useUi.setState({ channelRefreshMinutes: minutes });
  const server = channelsServer();
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const hook = renderHook(
    () => {
      useChannelAutoRefresh();
      return useChannels();
    },
    { wrapper }
  );
  await act(() => vi.advanceTimersByTimeAsync(10));
  expect(server.listRequests).toHaveLength(1);
  return { server, hook, wrapper };
}

describe('automatic refresh of the channel list', () => {
  it.each([15, 30, 60, 180, 360] as const)('asks for the list only once it is %i minutes old', async (minutes) => {
    const { server, hook } = await start(minutes);
    server.channels.push(channel(2, 'Joined'));

    await pass(minutes - 1);
    expect(server.listRequests).toHaveLength(1);
    await pass(2);

    expect(server.listRequests).toHaveLength(2);
    expect(hook.result.current.data?.map((c) => c.name)).toEqual(['Music', 'Joined']);
  });

  it('asks for nothing while the page is hidden and catches up when it becomes visible', async () => {
    const { server } = await start();
    visibility = 'hidden';
    await pass(5 * 60);
    await fire(window, 'focus');
    await fire(document, 'visibilitychange');
    expect(server.listRequests).toHaveLength(1);

    visibility = 'visible';
    await fire(document, 'visibilitychange');

    expect(server.listRequests).toHaveLength(2);
  });

  it('checks the age when the window gets the focus back', async () => {
    const { server } = await start();
    skipClock(30);
    await fire(window, 'focus');
    expect(server.listRequests).toHaveLength(1);

    skipClock(31);
    await fire(window, 'focus');

    expect(server.listRequests).toHaveLength(2);
  });

  it('never asks with "Never"', async () => {
    const { server } = await start(0);
    await pass(24 * 60);
    await fire(window, 'focus');
    await fire(document, 'visibilitychange');

    expect(server.listRequests).toHaveLength(1);
  });

  it('applies a new interval without reloading', async () => {
    const { server } = await start(0);
    await pass(20);
    act(() => useUi.getState().setChannelRefreshMinutes(15));
    await pass(1);
    expect(server.listRequests).toHaveLength(2);

    act(() => useUi.getState().setChannelRefreshMinutes(0));
    await pass(120);
    expect(server.listRequests).toHaveLength(2);
  });

  it('after a failure waits another whole interval, keeps the list and shows no warning', async () => {
    const warning = vi.spyOn(toast, 'error');
    const { server, hook } = await start();
    server.listFails = true;
    await pass(61);
    expect(server.listRequests).toHaveLength(2);

    await pass(58);
    await fire(window, 'focus');
    expect(server.listRequests).toHaveLength(2);
    await pass(3);

    expect(server.listRequests).toHaveLength(3);
    expect(hook.result.current.data?.map((c) => c.name)).toEqual(['Music']);
    expect(warning).not.toHaveBeenCalled();
  });

  it.each([
    ['saved', false],
    ['rejected', true]
  ])('is not put off by a %s favourite', async (_result, favouriteFails) => {
    const { server, hook, wrapper } = await start();
    server.favouriteFails = favouriteFails;
    const favourite = renderHook(() => useToggleFavourite(), { wrapper });
    await pass(50);
    act(() => favourite.result.current.mutate({ id: 1, favourite: true }));
    await act(() => vi.advanceTimersByTimeAsync(10));
    expect(hook.result.current.data?.[0].isFavorite).toBe(!favouriteFails);
    expect(server.listRequests).toHaveLength(1);

    await pass(11);

    expect(server.listRequests).toHaveLength(2);
  });

  it('stops when the signed-in layout goes away', async () => {
    const { server, hook } = await start();
    hook.unmount();
    skipClock(120);
    await pass(2);
    await fire(window, 'focus');

    expect(server.listRequests).toHaveLength(1);
  });
});

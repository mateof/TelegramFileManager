import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Toaster, toast, TooltipProvider } from '@tfm/ui';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { queryKeys } from '@/lib/queryKeys';
import { useUi, type ChannelTab } from '@/stores/ui';
import { channel, channelsServer } from '@/test/channelsServer';
import { ChannelList } from './ChannelList';
import { refreshChannels } from './useChannels';

beforeEach(() => {
  localStorage.removeItem('tfm.web.ui');
  useUi.setState({ channelTab: 'all', favouritesOnly: false });
  vi.spyOn(HTMLElement.prototype, 'offsetHeight', 'get').mockReturnValue(600);
  vi.spyOn(HTMLElement.prototype, 'offsetWidth', 'get').mockReturnValue(280);
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(600);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(280);
});

function renderList({ tab = 'all', isAdmin = true }: { tab?: ChannelTab; isAdmin?: boolean } = {}) {
  useUi.setState({ channelTab: tab });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  if (!isAdmin)
    client.setQueryData(queryKeys.webAuthStatus, {
      passwordSet: true,
      authenticated: true,
      lanBypassEnabled: false,
      lanBypassActive: false,
      user: { id: 'u1', name: 'Ana', isAdmin: false, permissions: { sections: [], channels: [], allChannels: true, maxAge: null } }
    });
  render(
    <QueryClientProvider client={client}>
      <TooltipProvider>
        <MemoryRouter>
          <ChannelList />
        </MemoryRouter>
      </TooltipProvider>
      <Toaster />
    </QueryClientProvider>
  );
  return { client, user: userEvent.setup() };
}

const refreshButton = () => screen.getByRole('button', { name: 'Refresh the channel list' });
const link = (name: string) => screen.queryByRole('link', { name: new RegExp(name) });

describe('refresh button of the channel list', () => {
  it.each([
    ['the administrator', true],
    ['a user who is not administrator', false]
  ])('shows a newly joined channel to %s without reloading the page', async (_who, isAdmin) => {
    const server = channelsServer();
    const { user } = renderList({ isAdmin });
    expect(await screen.findByRole('link', { name: /Music/ })).toBeInTheDocument();

    server.channels.push(channel(2, 'Joined'));
    await user.click(refreshButton());

    expect(await screen.findByRole('link', { name: /Joined/ })).toBeInTheDocument();
    expect(server.listRequests).toHaveLength(2);
  });

  it('cannot be pressed again while the list is being requested', async () => {
    const server = channelsServer();
    const { user } = renderList();
    await screen.findByRole('link', { name: /Music/ });

    server.hold();
    await user.click(refreshButton());
    await waitFor(() => expect(refreshButton()).toBeDisabled());
    await user.click(refreshButton());
    expect(server.listRequests).toHaveLength(2);

    act(() => server.release());
    await waitFor(() => expect(refreshButton()).toBeEnabled());
  });

  it('warns and keeps the visible list when the refresh fails', async () => {
    const server = channelsServer();
    const { user } = renderList();
    await screen.findByRole('link', { name: /Music/ });

    server.listFails = true;
    await user.click(refreshButton());

    expect(await screen.findByText('Could not refresh the channel list')).toBeInTheDocument();
    expect(screen.getByText('Telegram is unreachable')).toBeInTheDocument();
    expect(link('Music')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
  });

  it('warns and keeps the visible folders when only the folders fail', async () => {
    const server = channelsServer();
    const { user } = renderList({ tab: 'folders' });
    await screen.findByRole('button', { name: /Media/ });

    const warning = vi.spyOn(toast, 'error');
    server.foldersFail = true;
    await user.click(refreshButton());

    await waitFor(() => expect(warning).toHaveBeenCalledWith('Could not refresh the channel list', { description: 'Telegram is unreachable' }));
    expect(screen.getByRole('button', { name: /Media/ })).toBeInTheDocument();
  });
});

describe('folders and the channel list', () => {
  it('are requested only after the first load of the list ends', async () => {
    const server = channelsServer();
    server.hold();
    renderList({ tab: 'folders' });
    await waitFor(() => expect(server.listRequests).toHaveLength(1));
    expect(server.folderRequests).toBe(0);

    act(() => server.release());

    expect(await screen.findByRole('button', { name: /Media/ })).toBeInTheDocument();
    expect(server.folderRequests).toBe(1);
  });

  it('are still requested when the first load of the list fails', async () => {
    const server = channelsServer();
    server.listFails = true;
    renderList({ tab: 'folders' });

    expect(await screen.findByRole('button', { name: /Media/ })).toBeInTheDocument();
    expect(server.listRequests).toHaveLength(1);
    expect(server.folderRequests).toBe(1);
  });

  it('are requested after the refreshed list and include the new channel', async () => {
    const server = channelsServer();
    const { user } = renderList({ tab: 'folders' });
    await user.click(await screen.findByRole('button', { name: /Media/ }));
    expect(server.folderRequests).toBe(1);

    server.channels.push(channel(2, 'Joined'));
    server.hold();
    await user.click(refreshButton());
    await waitFor(() => expect(server.listRequests).toHaveLength(2));
    expect(server.folderRequests).toBe(1);

    act(() => server.release());

    expect(await screen.findByRole('link', { name: /Joined/ })).toBeInTheDocument();
    expect(server.folderRequests).toBe(2);
  });
});

describe('simultaneous refreshes', () => {
  it('share one request for the list and one for the folders', async () => {
    const server = channelsServer();
    const { client } = renderList({ tab: 'folders' });
    await screen.findByRole('button', { name: /Media/ });

    await act(() => Promise.all([refreshChannels(client), refreshChannels(client)]));

    expect(server.listRequests).toHaveLength(2);
    expect(server.folderRequests).toBe(2);
  });

  it('a restart cancels the request in flight and ends with the newer list, without errors', async () => {
    const server = channelsServer();
    const { client } = renderList();
    await screen.findByRole('link', { name: /Music/ });

    server.hold();
    let first!: Promise<void>;
    act(() => {
      first = refreshChannels(client);
    });
    await waitFor(() => expect(server.listRequests).toHaveLength(2));

    server.channels.push(channel(2, 'Joined'));
    server.held = false;
    await act(() => Promise.all([first, refreshChannels(client, { restart: true })]));

    expect(server.listRequests[1].aborted).toBe(true);
    expect(server.listRequests).toHaveLength(3);
    expect(await screen.findByRole('link', { name: /Joined/ })).toBeInTheDocument();
  });

  it('a restart during the very first load also asks for the list again', async () => {
    const server = channelsServer();
    server.hold();
    const { client } = renderList();
    await waitFor(() => expect(server.listRequests).toHaveLength(1));

    server.channels.push(channel(2, 'Joined'));
    let restarted!: Promise<void>;
    act(() => {
      restarted = refreshChannels(client, { restart: true });
    });
    act(() => server.release());
    await act(() => restarted);

    expect(server.listRequests).toHaveLength(2);
    expect(await screen.findByRole('link', { name: /Joined/ })).toBeInTheDocument();
  });

  it('a restart asks for the folders once, and the replaced refresh waits for the new one', async () => {
    const server = channelsServer();
    const { client } = renderList({ tab: 'folders' });
    await screen.findByRole('button', { name: /Media/ });
    expect(server.folderRequests).toBe(1);

    server.hold();
    const settled: string[] = [];
    let both!: Promise<unknown>;
    act(() => {
      const replaced = refreshChannels(client).then(() => settled.push('replaced'));
      const restarted = refreshChannels(client, { restart: true }).then(() => settled.push('restarted'));
      both = Promise.all([replaced, restarted]);
    });
    await waitFor(() => expect(server.listRequests).toHaveLength(3));
    expect(settled).toEqual([]);
    act(() => server.release());
    await act(() => both);

    expect(server.folderRequests).toBe(2);
    expect(settled).toHaveLength(2);
  });
});

describe('a favourite changed while the list is being refreshed', () => {
  const star = (name: string) => within(link(name)!).getByRole('button');

  async function refreshAndHold() {
    const server = channelsServer();
    server.channels = [channel(1, 'Music'), channel(3, 'Old')];
    const { user } = renderList();
    await screen.findByRole('link', { name: /Music/ });
    server.channels.push(channel(2, 'Joined'));
    server.hold();
    await user.click(refreshButton());
    await waitFor(() => expect(server.listRequests).toHaveLength(2));
    server.held = false;
    return { server, user };
  }

  it.each([
    ['is saved', false],
    ['cannot be saved', true]
  ])('still brings the new channel when it %s', async (_result, favouriteFails) => {
    const { server, user } = await refreshAndHold();
    server.favouriteFails = favouriteFails;

    await user.click(star('Music'));

    expect(await screen.findByRole('link', { name: /Joined/ })).toBeInTheDocument();
    expect(star('Music')).toHaveAttribute('aria-pressed', String(!favouriteFails));
    expect(server.listRequests).toHaveLength(3);
  });

  it('waits for every pending favourite, so none is lost', async () => {
    const { server, user } = await refreshAndHold();
    server.favouritesHeld = true;
    await user.click(star('Music'));
    await user.click(star('Old'));
    await waitFor(() => expect(server.pendingFavourites).toHaveLength(2));

    await act(async () => server.pendingFavourites[0]());
    await waitFor(() => expect(server.channels[0].isFavorite).toBe(true));
    expect(star('Old')).toHaveAttribute('aria-pressed', 'true');
    expect(server.listRequests).toHaveLength(2);
    await act(async () => server.pendingFavourites[1]());

    expect(await screen.findByRole('link', { name: /Joined/ })).toBeInTheDocument();
    expect(star('Music')).toHaveAttribute('aria-pressed', 'true');
    expect(star('Old')).toHaveAttribute('aria-pressed', 'true');
    expect(server.listRequests).toHaveLength(3);
  });

  it('warns when the repeated refresh fails', async () => {
    const { server, user } = await refreshAndHold();
    const warning = vi.spyOn(toast, 'error');
    server.listFails = true;

    await user.click(star('Music'));

    await waitFor(() => expect(warning).toHaveBeenCalledWith('Could not refresh the channel list', { description: 'Telegram is unreachable' }));
    expect(star('Music')).toHaveAttribute('aria-pressed', 'true');
  });

  it('stays silent when the interrupted refresh was automatic and the repeated one fails', async () => {
    const server = channelsServer();
    const { client, user } = renderList();
    await screen.findByRole('link', { name: /Music/ });
    const warning = vi.spyOn(toast, 'error');
    server.hold();
    act(() => void refreshChannels(client));
    await waitFor(() => expect(server.listRequests).toHaveLength(2));
    server.held = false;
    server.listFails = true;

    await user.click(star('Music'));
    await waitFor(() => expect(client.getQueryState(queryKeys.channels)?.status).toBe('error'));
    await waitFor(() => expect(refreshButton()).toBeEnabled());

    expect(server.listRequests).toHaveLength(3);
    expect(warning).not.toHaveBeenCalled();
  });

  it('does not warn about the interrupted refresh when the list had never loaded', async () => {
    const server = channelsServer();
    server.listFails = true;
    const { client, user } = renderList({ tab: 'folders' });
    await user.click(await screen.findByRole('button', { name: /Media/ }));
    const warning = vi.spyOn(toast, 'error');
    server.listFails = false;
    server.hold();
    await user.click(refreshButton());
    await waitFor(() => expect(server.listRequests).toHaveLength(2));
    server.held = false;

    await user.click(star('Music'));
    await waitFor(() => expect(client.getQueryState(queryKeys.channels)?.status).toBe('success'));

    expect(warning).not.toHaveBeenCalled();
  });

  it.each([
    ['works', false],
    ['fails', true]
  ])('shows the saved favourite in its folder, asking once, when the repeated refresh %s', async (_result, listFails) => {
    const server = channelsServer();
    const { user } = renderList({ tab: 'folders' });
    await user.click(await screen.findByRole('button', { name: /Media/ }));
    server.hold();
    await user.click(refreshButton());
    await waitFor(() => expect(server.listRequests).toHaveLength(2));
    server.held = false;
    server.favouritesHeld = true;
    await user.click(star('Music'));
    await waitFor(() => expect(server.pendingFavourites).toHaveLength(1));
    await waitFor(() => expect(refreshButton()).toBeEnabled());
    const foldersBefore = server.folderRequests;

    server.listFails = listFails;
    await act(async () => server.pendingFavourites[0]());

    await waitFor(() => expect(star('Music')).toHaveAttribute('aria-pressed', 'true'));
    expect(server.folderRequests).toBe(foldersBefore + 1);
  });
});

describe('a favourite that cannot be saved', () => {
  it('keeps the channels that a refresh brought meanwhile', async () => {
    const server = channelsServer();
    const { user } = renderList();
    await screen.findByRole('link', { name: /Music/ });
    const musicStar = () => within(link('Music')!).getByRole('button');
    const warning = vi.spyOn(toast, 'error');
    server.favouritesHeld = true;
    server.favouriteFails = true;
    await user.click(musicStar());
    await waitFor(() => expect(server.pendingFavourites).toHaveLength(1));
    server.channels.push(channel(2, 'Joined'));
    await user.click(refreshButton());
    await screen.findByRole('link', { name: /Joined/ });

    await act(async () => server.pendingFavourites[0]());

    await waitFor(() => expect(warning).toHaveBeenCalledWith('Could not update the favourites', { description: 'Telegram is unreachable' }));
    expect(link('Joined')).toBeInTheDocument();
    expect(musicStar()).toHaveAttribute('aria-pressed', 'false');
  });
});

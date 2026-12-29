import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Toaster } from '@tfm/ui';
import { MemoryRouter } from 'react-router';
import { describe, expect, it } from 'vitest';
import { channel, channelsServer } from '@/test/channelsServer';
import ChannelsIndexPage from './ChannelsIndexPage';

function renderPage() {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter>
        <ChannelsIndexPage />
      </MemoryRouter>
      <Toaster />
    </QueryClientProvider>
  );
  return userEvent.setup();
}

describe('channels page', () => {
  it('brings the new channels with its refresh button', async () => {
    const server = channelsServer();
    const user = renderPage();
    await screen.findByText('Music');

    server.channels.push(channel(2, 'Joined'));
    await user.click(screen.getByRole('button', { name: 'Refresh' }));

    expect(await screen.findByText('Joined')).toBeInTheDocument();
  });

  it('shows a new channel without index under "All" after refreshing', async () => {
    const server = channelsServer();
    const user = renderPage();
    await screen.findByText('Music');

    server.channels.push({ ...channel(2, 'Joined'), hasDatabase: false });
    await user.click(screen.getByRole('radio', { name: 'All' }));
    expect(screen.queryByText('Joined')).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Refresh' }));

    expect(await screen.findByText('Joined')).toBeInTheDocument();
  });

  it('warns and keeps the channels when the refresh fails', async () => {
    const server = channelsServer();
    const user = renderPage();
    await screen.findByText('Music');

    server.listFails = true;
    await user.click(screen.getByRole('button', { name: 'Refresh' }));

    expect(await screen.findByText('Could not refresh the channel list')).toBeInTheDocument();
    expect(screen.getByText('Music')).toBeInTheDocument();
  });
});

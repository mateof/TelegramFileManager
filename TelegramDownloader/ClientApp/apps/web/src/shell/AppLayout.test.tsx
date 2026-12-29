import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { describe, expect, it, vi } from 'vitest';
import { AppLayout } from './AppLayout';
import { useChannelAutoRefresh } from './useChannelAutoRefresh';

vi.mock('./useChannelAutoRefresh', () => ({ useChannelAutoRefresh: vi.fn() }));
vi.mock('./Sidebar', () => ({ Sidebar: () => null }));
vi.mock('./TopBar', () => ({ TopBar: () => null }));
vi.mock('./MobileNav', () => ({ BottomNav: () => null, MobileDrawer: () => null }));
vi.mock('./CommandPaletteHost', () => ({ CommandPaletteHost: () => null }));
vi.mock('@/features/player/PlayerSlot', () => ({ PlayerSlot: () => null }));
vi.mock('@/features/maintenance/ChannelCommands', () => ({ ChannelCommands: () => null }));
vi.mock('@/features/files/archives/ArchiveProgressHost', () => ({ ArchiveProgressHost: () => null }));
vi.mock('@/features/files/deletes/DeleteProgressHost', () => ({ DeleteProgressHost: () => null }));

describe('<AppLayout>', () => {
  it('keeps the channel list up to date while signed in', () => {
    render(
      <QueryClientProvider client={new QueryClient()}>
        <RouterProvider router={createMemoryRouter([{ path: '/', element: <AppLayout /> }])} />
      </QueryClientProvider>
    );

    expect(useChannelAutoRefresh).toHaveBeenCalled();
  });
});

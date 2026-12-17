import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen } from '@testing-library/react';
import { TooltipProvider } from '@tfm/ui';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { queryKeys } from '@/lib/queryKeys';
import { useUi } from '@/stores/ui';
import { Sidebar } from './Sidebar';

vi.mock('@/lib/api', () => ({
  api: {
    channels: {
      list: vi.fn(async () => ({
        items: [
          { id: 1, name: 'Music', isOwner: true, isFavorite: false, hasDatabase: true, type: 'channel' },
          { id: 2, name: 'Family', isOwner: false, isFavorite: false, hasDatabase: false, type: 'group', isForum: true }
        ],
        page: { hasNext: false }
      }))
    }
  },
  errorMessage: (e: unknown) => String(e)
}));

function renderSidebar(inDrawer: boolean, user?: { library: boolean; channels: number[] }) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  if (user)
    client.setQueryData(queryKeys.webAuthStatus, {
      passwordSet: true,
      authenticated: true,
      lanBypassEnabled: false,
      lanBypassActive: false,
      user: { id: 'u1', name: 'Ana', isAdmin: false, permissions: { sections: user.library ? ['library'] : [], channels: user.channels, maxAge: 12 } }
    });
  render(
    <QueryClientProvider client={client}>
      <TooltipProvider>
        <MemoryRouter>
          <div style={{ height: 800 }}>
            <Sidebar inDrawer={inDrawer} />
          </div>
        </MemoryRouter>
      </TooltipProvider>
    </QueryClientProvider>
  );
}

beforeEach(() => {
  localStorage.removeItem('tfm.web.ui');
  useUi.setState({ drawerCollapsedSections: [], drawerChannelsExpanded: false, sidebarNavHeight: null });
});

describe('<Sidebar> in the mobile drawer', () => {
  it('folds navigation sections and remembers it', () => {
    renderSidebar(true);
    const media = screen.getByRole('button', { name: /Media/ });
    expect(media).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByRole('link', { name: 'Playlists' })).toBeInTheDocument();

    fireEvent.click(media);
    expect(media).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('link', { name: 'Playlists' })).toBeNull();
    expect(screen.getByRole('link', { name: 'Local files' })).toBeInTheDocument();
    expect(useUi.getState().drawerCollapsedSections).toEqual(['media']);
    expect(localStorage.getItem('tfm.web.ui')).toContain('"drawerCollapsedSections":["media"]');
  });

  it('expands the channel list to the whole drawer and back', () => {
    renderSidebar(true);
    fireEvent.click(screen.getByRole('button', { name: 'Expand the channel list' }));
    expect(screen.queryByRole('navigation', { name: 'Main navigation' })).toBeNull();
    expect(screen.getByLabelText('Filter channels')).toBeInTheDocument();
    expect(useUi.getState().drawerChannelsExpanded).toBe(true);

    fireEvent.click(screen.getByRole('button', { name: 'Show the menu' }));
    expect(screen.getByRole('navigation', { name: 'Main navigation' })).toBeInTheDocument();
    expect(useUi.getState().drawerChannelsExpanded).toBe(false);
  });
});

describe('<Sidebar> on desktop', () => {
  it('keeps plain section titles and no expand button, even with drawer state saved', () => {
    useUi.setState({ drawerCollapsedSections: ['media'], drawerChannelsExpanded: true });
    renderSidebar(false);
    expect(screen.getByRole('navigation', { name: 'Main navigation' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Playlists' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Media/ })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Expand the channel list' })).toBeNull();
  });
});

/** Gives the navigation a layout (jsdom has none): its content, top and the sidebar bottom. */
function layout(contentHeight: number, top = 56, sidebarBottom = 900) {
  const nav = screen.getByRole('navigation', { name: 'Main navigation' });
  Object.defineProperty(nav, 'scrollHeight', { configurable: true, value: contentHeight });
  nav.getBoundingClientRect = () => {
    const height = useUi.getState().sidebarNavHeight ?? contentHeight;
    return { top, bottom: top + height, height, left: 0, right: 0, width: 0, x: 0, y: top, toJSON: () => ({}) };
  };
  const container = nav.parentElement!;
  container.getBoundingClientRect = () =>
    ({ top: 0, bottom: sidebarBottom, height: sidebarBottom, left: 0, right: 0, width: 0, x: 0, y: 0, toJSON: () => ({}) });
  return nav;
}

describe('<Sidebar> navigation divider', () => {
  it('is only on the desktop sidebar', () => {
    renderSidebar(true);
    expect(screen.queryByRole('separator', { name: 'Resize the channel list' })).toBeNull();
  });

  it('shrinks the navigation with the keyboard and remembers it', () => {
    renderSidebar(false);
    const nav = layout(500);
    const divider = screen.getByRole('separator', { name: 'Resize the channel list' });
    fireEvent.keyDown(divider, { key: 'ArrowUp' });
    expect(useUi.getState().sidebarNavHeight).toBe(476);
    expect(nav).toHaveStyle({ height: '476px' });
    expect(localStorage.getItem('tfm.web.ui')).toContain('"sidebarNavHeight":476');
  });

  it('follows the pointer and never hides the channels nor the whole navigation', () => {
    renderSidebar(false);
    layout(500, 56, 600);
    const divider = screen.getByRole('separator', { name: 'Resize the channel list' });
    fireEvent.pointerDown(divider, { button: 0, clientY: 556, pointerId: 1 });
    fireEvent.pointerMove(divider, { clientY: 300, pointerId: 1 });
    expect(useUi.getState().sidebarNavHeight).toBe(244);
    fireEvent.pointerMove(divider, { clientY: -500, pointerId: 1 });
    expect(useUi.getState().sidebarNavHeight).toBe(48);
    // The channel list keeps 160 px: 600 - 56 - 160
    fireEvent.pointerMove(divider, { clientY: 2000, pointerId: 1 });
    expect(useUi.getState().sidebarNavHeight).toBe(384);
    fireEvent.pointerUp(divider, { pointerId: 1 });
  });

  it('goes back to the full navigation on double click or End', () => {
    useUi.setState({ sidebarNavHeight: 200 });
    renderSidebar(false);
    layout(500);
    const divider = screen.getByRole('separator', { name: 'Resize the channel list' });
    fireEvent.doubleClick(divider);
    expect(useUi.getState().sidebarNavHeight).toBeNull();
    useUi.setState({ sidebarNavHeight: 200 });
    fireEvent.keyDown(divider, { key: 'End' });
    expect(useUi.getState().sidebarNavHeight).toBeNull();
  });
});

describe('<Sidebar> channel tabs', () => {
  it('has a Groups tab', async () => {
    useUi.setState({ channelTab: 'all', favouritesOnly: false });
    renderSidebar(false);
    fireEvent.click(await screen.findByRole('tab', { name: 'Groups' }));
    expect(useUi.getState().channelTab).toBe('groups');
  });
});

describe('<Sidebar> for a user', () => {
  it('shows only what it was given, without the administrator tools', () => {
    renderSidebar(false, { library: true, channels: [1] });
    expect(screen.getByRole('link', { name: 'Library' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Settings' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Local files' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Transfers' })).toBeNull();
    expect(screen.getByLabelText('Filter channels')).toBeInTheDocument();
    expect(screen.queryByRole('tablist', { name: 'Channel filter' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Add to favourites' })).toBeNull();
  });

  it('has no channel list without channels', () => {
    renderSidebar(false, { library: true, channels: [] });
    expect(screen.queryByLabelText('Filter channels')).toBeNull();
  });
});

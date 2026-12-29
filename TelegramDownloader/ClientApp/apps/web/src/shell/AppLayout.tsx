import { cn, Spinner, useMediaQuery, useSwipe } from '@tfm/ui';
import { Suspense, useRef } from 'react';
import { Outlet, useNavigation } from 'react-router';
import { hasChannels, useMe } from '@/auth/useMe';
import { ArchiveProgressHost } from '@/features/files/archives/ArchiveProgressHost';
import { DeleteProgressHost } from '@/features/files/deletes/DeleteProgressHost';
import { ChannelCommands } from '@/features/maintenance/ChannelCommands';
import { PlayerSlot } from '@/features/player/PlayerSlot';
import { t } from '@/i18n';
import { useUi } from '@/stores/ui';
import { CommandPaletteHost } from './CommandPaletteHost';
import { BottomNav, ChannelsDrawer, MobileDrawer } from './MobileNav';
import { Sidebar } from './Sidebar';
import { TopBar } from './TopBar';
import { useChannelAutoRefresh } from './useChannelAutoRefresh';
import { useScrollMemory } from './useScrollMemory';

function RouteFallback() {
  return (
    <div className="flex flex-1 items-center justify-center py-24 text-fg-muted">
      <Spinner size="lg" />
    </div>
  );
}

/**
 * Signed-in layout:
 *
 * ```
 * ┌──────────┬──────────────────────────────┐
 * │          │ TopBar                       │
 * │ Sidebar  ├──────────────────────────────┤
 * │ (lg+)    │ <Outlet/> (scrolls)          │
 * │          ├──────────────────────────────┤
 * │          │ PlayerSlot (global player)   │
 * └──────────┴──────────────────────────────┘
 *              BottomNav (< lg)
 * ```
 *
 * Below lg the pages are in a drawer on the left (swipe right) and the
 * channels in another on the right (swipe left); the top bar opens both too.
 *
 * The content area is the scroll container (`#tfm-main`): pages that need
 * their own full-height layout (file manager) can use `h-full`.
 */
export function AppLayout() {
  const collapsed = useUi((s) => s.sidebarCollapsed);
  const navigation = useNavigation();
  const loading = navigation.state === 'loading';
  useChannelAutoRefresh();
  const root = useRef<HTMLDivElement>(null);
  const main = useScrollMemory<HTMLElement>();
  const drawers = !useMediaQuery('(min-width: 1024px)');
  const channels = hasChannels(useMe());
  useSwipe(
    root,
    (direction) => {
      const ui = useUi.getState();
      if (direction === 'right') ui.setMobileNavOpen(true);
      else if (channels) ui.setMobileChannelsOpen(true);
    },
    drawers
  );

  return (
    // Side safe-area insets (landscape phones with a notch, installed app); the
    // top bar, sidebar and bottom nav pad the top/bottom insets themselves.
    <div ref={root} className="relative flex h-dvh overflow-hidden pl-[env(safe-area-inset-left)] pr-[env(safe-area-inset-right)]">
      <div aria-hidden className="tfm-ambient" />
      <a
        href="#tfm-main"
        className="sr-only z-50 rounded-lg bg-primary px-3 py-2 text-on-accent focus:not-sr-only focus:fixed focus:left-3 focus:top-3"
      >
        {t('Skip to content')}
      </a>

      <aside
        className={cn(
          'glass relative z-20 hidden shrink-0 border-r border-border pt-[env(safe-area-inset-top)] transition-[width] duration-300 ease-out-soft lg:block',
          collapsed ? 'w-16' : 'w-72'
        )}
      >
        <Sidebar collapsed={collapsed} />
      </aside>

      <div className="relative z-10 flex min-w-0 flex-1 flex-col">
        <TopBar />
        <div
          aria-hidden
          className={cn(
            'pointer-events-none absolute inset-x-0 top-[calc(3.5rem+env(safe-area-inset-top))] z-40 h-0.5 origin-left bg-primary transition-[opacity,transform] duration-500',
            loading ? 'scale-x-75 opacity-100' : 'scale-x-0 opacity-0'
          )}
        />
        {/* The wrapper anchors the delete and archive progress above the player and the bottom nav */}
        <div className="relative flex min-h-0 flex-1 flex-col">
          <main ref={main} id="tfm-main" tabIndex={-1} className="flex min-h-0 flex-1 flex-col overflow-y-auto outline-none">
            <Suspense fallback={<RouteFallback />}>
              <Outlet />
            </Suspense>
          </main>
          <div className="pointer-events-none absolute inset-x-3 bottom-3 z-30 flex max-h-[70%] flex-col gap-2 overflow-y-auto sm:left-4 sm:right-auto sm:w-[22rem]">
            <DeleteProgressHost />
            <ArchiveProgressHost />
          </div>
        </div>
        <PlayerSlot />
        <BottomNav />
      </div>

      <MobileDrawer />
      <ChannelsDrawer />
      <CommandPaletteHost />
      <ChannelCommands />
    </div>
  );
}

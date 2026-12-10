import { cn, IconButton, Tooltip } from '@tfm/ui';
import { ChevronDown, PanelLeftClose, PanelLeftOpen } from 'lucide-react';
import { useRef, type KeyboardEvent, type PointerEvent, type RefObject } from 'react';
import { NavLink } from 'react-router';
import { t } from '@/i18n';
import { useUi } from '@/stores/ui';
import { homeOf, useMe } from '@/auth/useMe';
import { ChannelList } from './ChannelList';
import { Logo } from './Logo';
import { navSections, type NavItem } from './nav';

function NavEntry({ item, collapsed, onNavigate }: { item: NavItem; collapsed: boolean; onNavigate?: () => void }) {
  const Icon = item.icon;
  const link = (
    <NavLink
      to={item.to}
      onClick={onNavigate}
      className={({ isActive }) =>
        cn(
          'relative flex h-9 items-center gap-3 rounded-lg px-2.5 text-sm font-medium text-fg-muted outline-none transition-colors',
          'hover:bg-surface-2 hover:text-fg focus-visible:ring-2 focus-visible:ring-ring',
          isActive && 'bg-primary-soft text-fg [&_svg]:text-accent-400',
          collapsed && 'justify-center px-0'
        )
      }
    >
      <Icon className="size-4.5 shrink-0" />
      {!collapsed && <span className="truncate">{item.label}</span>}
    </NavLink>
  );
  return collapsed ? (
    <Tooltip content={item.label} side="right">
      {link}
    </Tooltip>
  ) : (
    link
  );
}

/** Smallest height of the navigation and of the channel list when dragging the divider. */
const MIN_NAV_HEIGHT = 48;
const MIN_CHANNELS_HEIGHT = 160;
const KEY_STEP = 24;

/**
 * Divider between the navigation and the channel list of the desktop sidebar:
 * drag it (or use the arrow keys) to give the channels more room. The height
 * is remembered; double click or End goes back to the full navigation.
 */
function NavResizer({ navRef, containerRef }: { navRef: RefObject<HTMLElement | null>; containerRef: RefObject<HTMLElement | null> }) {
  const navHeight = useUi((s) => s.sidebarNavHeight);
  const setNavHeight = useUi((s) => s.setSidebarNavHeight);
  const drag = useRef<{ startY: number; startHeight: number } | null>(null);

  // Tallest useful height: the whole navigation, leaving room for the channels
  const maxHeight = () => {
    const nav = navRef.current;
    const container = containerRef.current;
    if (!nav || !container) return Number.POSITIVE_INFINITY;
    const room = container.getBoundingClientRect().bottom - nav.getBoundingClientRect().top - MIN_CHANNELS_HEIGHT;
    return Math.max(MIN_NAV_HEIGHT, Math.min(nav.scrollHeight, room));
  };
  const apply = (height: number) => {
    const nav = navRef.current;
    const clamped = Math.min(Math.max(height, MIN_NAV_HEIGHT), maxHeight());
    // Dragged back to the full navigation: follow its natural height again
    setNavHeight(nav && clamped >= nav.scrollHeight ? null : clamped);
  };
  const current = () => navRef.current?.getBoundingClientRect().height ?? navHeight ?? 0;

  const onPointerDown = (e: PointerEvent<HTMLDivElement>) => {
    if (e.button !== 0) return;
    e.preventDefault();
    e.currentTarget.setPointerCapture?.(e.pointerId);
    drag.current = { startY: e.clientY, startHeight: current() };
  };
  const onPointerMove = (e: PointerEvent<HTMLDivElement>) => {
    if (!drag.current) return;
    apply(drag.current.startHeight + e.clientY - drag.current.startY);
  };
  const onPointerUp = (e: PointerEvent<HTMLDivElement>) => {
    drag.current = null;
    if (e.currentTarget.hasPointerCapture?.(e.pointerId)) e.currentTarget.releasePointerCapture(e.pointerId);
  };
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const moves: Record<string, () => void> = {
      ArrowUp: () => apply(current() - KEY_STEP),
      ArrowDown: () => apply(current() + KEY_STEP),
      Home: () => apply(MIN_NAV_HEIGHT),
      End: () => setNavHeight(null)
    };
    const move = moves[e.key];
    if (!move) return;
    e.preventDefault();
    move();
  };

  return (
    <div
      role="separator"
      aria-orientation="horizontal"
      aria-label={t('Resize the channel list')}
      aria-valuemin={MIN_NAV_HEIGHT}
      aria-valuenow={navHeight ?? undefined}
      tabIndex={0}
      title={t('Drag to resize the channel list; double click to reset')}
      onPointerDown={onPointerDown}
      onPointerMove={onPointerMove}
      onPointerUp={onPointerUp}
      onPointerCancel={onPointerUp}
      onDoubleClick={() => setNavHeight(null)}
      onKeyDown={onKeyDown}
      className="group mx-3 flex h-2.5 shrink-0 cursor-row-resize touch-none items-center outline-none"
    >
      <div className="h-px w-full bg-border transition-colors group-hover:h-0.5 group-hover:bg-accent-400 group-focus-visible:h-0.5 group-focus-visible:bg-accent-400" />
    </div>
  );
}

export interface SidebarProps {
  /** Icon rail (desktop collapsed). */
  collapsed?: boolean;
  /** Rendered inside the mobile drawer. */
  inDrawer?: boolean;
  onNavigate?: () => void;
}

export function Sidebar({ collapsed = false, inDrawer = false, onNavigate }: SidebarProps) {
  const toggleSidebar = useUi((s) => s.toggleSidebar);
  const foldedSections = useUi((s) => s.drawerCollapsedSections);
  const toggleSection = useUi((s) => s.toggleDrawerSection);
  const drawerChannelsExpanded = useUi((s) => s.drawerChannelsExpanded);
  const setDrawerChannelsExpanded = useUi((s) => s.setDrawerChannelsExpanded);
  const me = useMe();
  const sections = navSections(me);
  // In the drawer the channel list can take the whole height (the pages stay one tap away)
  const channelsOnly = inDrawer && drawerChannelsExpanded;
  // Desktop: the user can drag the divider to give the channel list more room
  const resizable = !inDrawer && !collapsed;
  const navHeight = useUi((s) => s.sidebarNavHeight);
  const containerRef = useRef<HTMLDivElement>(null);
  const navRef = useRef<HTMLElement>(null);

  return (
    <div ref={containerRef} className="flex h-full min-h-0 flex-col">
      <div className={cn('flex h-14 shrink-0 items-center gap-2 px-3', collapsed && 'justify-center px-0')}>
        {!collapsed && (
          <NavLink to={homeOf(me)} onClick={onNavigate} className="flex min-w-0 flex-1 items-center gap-2.5 rounded-lg px-1 py-1 outline-none focus-visible:ring-2 focus-visible:ring-ring">
            <Logo className="size-8" />
            <span className="flex min-w-0 flex-col leading-tight">
              <span className="truncate text-sm font-semibold tracking-tight text-fg">Telegram File Manager</span>
              <span className="text-[11px] text-fg-subtle">v{import.meta.env.APP_VERSION}</span>
            </span>
          </NavLink>
        )}
        {!inDrawer && (
          <IconButton
            label={collapsed ? t('Expand sidebar') : t('Collapse sidebar')}
            size="sm"
            onClick={toggleSidebar}
          >
            {collapsed ? <PanelLeftOpen /> : <PanelLeftClose />}
          </IconButton>
        )}
      </div>

      {!channelsOnly && (
        <>
          <nav
            ref={navRef}
            aria-label={t('Main navigation')}
            style={resizable && navHeight !== null ? { height: navHeight } : undefined}
            className={cn('flex min-h-0 shrink flex-col overflow-y-auto px-2 pb-2', inDrawer ? 'gap-1' : 'gap-3')}>
            {sections.map((section) => {
              // Sections fold in the drawer only (remembered), so the channels come up on a phone
              const folded = inDrawer && foldedSections.includes(section.id);
              return (
                <div key={section.id} className="flex flex-col gap-0.5">
                  {inDrawer ? (
                    <button
                      type="button"
                      aria-expanded={!folded}
                      onClick={() => toggleSection(section.id)}
                      className="flex h-8 shrink-0 items-center gap-1.5 rounded-lg px-2.5 text-[11px] font-semibold uppercase tracking-wider text-fg-subtle outline-none transition-colors hover:bg-surface-2 hover:text-fg focus-visible:ring-2 focus-visible:ring-ring"
                    >
                      <span className="min-w-0 flex-1 truncate text-left">{section.label}</span>
                      {folded && <span className="font-normal normal-case tracking-normal">{section.items.length}</span>}
                      <ChevronDown aria-hidden className={cn('size-3.5 shrink-0 transition-transform', folded && '-rotate-90')} />
                    </button>
                  ) : (
                    !collapsed && (
                      <span className="px-2.5 pb-1 pt-1.5 text-[11px] font-semibold uppercase tracking-wider text-fg-subtle">{section.label}</span>
                    )
                  )}
                  {!folded && section.items.map((item) => <NavEntry key={item.id} item={item} collapsed={collapsed} onNavigate={onNavigate} />)}
                </div>
              );
            })}
          </nav>

          {resizable ? (
            <NavResizer navRef={navRef} containerRef={containerRef} />
          ) : (
            <div className="mx-3 h-px shrink-0 bg-border" />
          )}
        </>
      )}
      {(me.isAdmin || me.channels.length > 0) && (
        <ChannelList
          collapsed={collapsed}
          onNavigate={onNavigate}
          expanded={channelsOnly}
          onExpandedChange={inDrawer ? setDrawerChannelsExpanded : undefined}
        />
      )}
    </div>
  );
}

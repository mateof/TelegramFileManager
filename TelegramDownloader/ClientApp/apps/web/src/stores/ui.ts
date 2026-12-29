import { create } from 'zustand';
import { persist } from 'zustand/middleware';

export type ChannelTab = 'mine' | 'favourites' | 'shared' | 'groups' | 'all' | 'folders';

export const CHANNEL_REFRESH_MINUTES = [0, 15, 30, 60, 180, 360] as const;
export type ChannelRefreshMinutes = (typeof CHANNEL_REFRESH_MINUTES)[number];
const DEFAULT_CHANNEL_REFRESH_MINUTES: ChannelRefreshMinutes = 60;

export function toChannelRefreshMinutes(value: unknown): ChannelRefreshMinutes {
  return CHANNEL_REFRESH_MINUTES.find((minutes) => minutes === value) ?? DEFAULT_CHANNEL_REFRESH_MINUTES;
}

interface UiState {
  /** Desktop sidebar collapsed to an icon rail. */
  sidebarCollapsed: boolean;
  /** Mobile drawer open. */
  mobileNavOpen: boolean;
  /** Mobile drawer with the channel list (right side) open. */
  mobileChannelsOpen: boolean;
  commandOpen: boolean;
  channelTab: ChannelTab;
  /** Sidebar shows favourites only (star toggle). */
  favouritesOnly: boolean;
  /** File manager: open folders with a single click (mouse). */
  singleClickFolders: boolean;
  channelRefreshMinutes: ChannelRefreshMinutes;
  /** Mobile drawer: ids of the navigation sections folded away. */
  drawerCollapsedSections: string[];
  /** Desktop sidebar: height (px) the user dragged the navigation to; null = its natural height. */
  sidebarNavHeight: number | null;
  toggleSidebar: () => void;
  setMobileNavOpen: (open: boolean) => void;
  setMobileChannelsOpen: (open: boolean) => void;
  setCommandOpen: (open: boolean) => void;
  setChannelTab: (tab: ChannelTab) => void;
  setFavouritesOnly: (on: boolean) => void;
  setSingleClickFolders: (on: boolean) => void;
  setChannelRefreshMinutes: (minutes: ChannelRefreshMinutes) => void;
  toggleDrawerSection: (id: string) => void;
  setSidebarNavHeight: (height: number | null) => void;
}

export const useUi = create<UiState>()(
  persist(
    (set) => ({
      sidebarCollapsed: false,
      mobileNavOpen: false,
      mobileChannelsOpen: false,
      commandOpen: false,
      channelTab: 'all',
      favouritesOnly: false,
      singleClickFolders: true,
      channelRefreshMinutes: DEFAULT_CHANNEL_REFRESH_MINUTES,
      drawerCollapsedSections: [],
      sidebarNavHeight: null,
      toggleSidebar: () => set((s) => ({ sidebarCollapsed: !s.sidebarCollapsed })),
      setMobileNavOpen: (mobileNavOpen) => set({ mobileNavOpen }),
      setMobileChannelsOpen: (mobileChannelsOpen) => set({ mobileChannelsOpen }),
      setCommandOpen: (commandOpen) => set({ commandOpen }),
      setChannelTab: (channelTab) => set({ channelTab }),
      setFavouritesOnly: (favouritesOnly) => set({ favouritesOnly }),
      setSingleClickFolders: (singleClickFolders) => set({ singleClickFolders }),
      setChannelRefreshMinutes: (channelRefreshMinutes) => set({ channelRefreshMinutes }),
      toggleDrawerSection: (id) =>
        set((s) => ({
          drawerCollapsedSections: s.drawerCollapsedSections.includes(id)
            ? s.drawerCollapsedSections.filter((x) => x !== id)
            : [...s.drawerCollapsedSections, id]
        })),
      setSidebarNavHeight: (sidebarNavHeight) =>
        set({ sidebarNavHeight: sidebarNavHeight === null ? null : Math.max(0, Math.round(sidebarNavHeight)) })
    }),
    {
      name: 'tfm.web.ui',
      partialize: ({ sidebarCollapsed, channelTab, favouritesOnly, singleClickFolders, channelRefreshMinutes, drawerCollapsedSections, sidebarNavHeight }) => ({
        sidebarCollapsed,
        channelTab,
        favouritesOnly,
        singleClickFolders,
        channelRefreshMinutes,
        drawerCollapsedSections,
        sidebarNavHeight
      }),
      merge: (persisted, current) => {
        const saved = persisted as Partial<UiState> | undefined;
        return { ...current, ...saved, channelRefreshMinutes: toChannelRefreshMinutes(saved?.channelRefreshMinutes) };
      }
    }
  )
);

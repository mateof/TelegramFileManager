import type { WebAuthUserDto } from "@tfm/api-client";
import { useQuery } from "@tanstack/react-query";
import { api } from "@/lib/api";
import { queryKeys } from "@/lib/queryKeys";

/** Who uses the web app and what it may open. */
export interface Me {
  name: string;
  isAdmin: boolean;
  /** Movies and series. */
  library: boolean;
  /** Channels it may browse (empty: none). */
  channels: number[];
  /** Highest age of the library it sees; null: no limit. */
  maxAge: number | null;
  /** May download files. */
  canDownload: boolean;
}

const ADMIN: Me = {
  name: "admin",
  isAdmin: true,
  library: true,
  channels: [],
  maxAge: null,
  canDownload: true,
};

/** The administrator unless the server says otherwise (servers without users, open mode). */
export function meOf(user?: WebAuthUserDto | null): Me {
  if (!user || user.isAdmin) return ADMIN;
  const p = user.permissions;
  return {
    name: user.name,
    isAdmin: false,
    library: p?.sections.includes("library") ?? false,
    channels: p?.channels ?? [],
    maxAge: p?.maxAge ?? null,
    canDownload: user.canDownload ?? p?.canDownload ?? false,
  };
}

/** Whether a user can open anything at all. */
export function hasAccess(me: Me): boolean {
  return me.isAdmin || me.library || me.channels.length > 0;
}

/** Where the app starts for this user. */
export function homeOf(me: Me): string {
  return me.isAdmin || !me.library ? "/channels" : "/library";
}

/**
 * The user of the web app, from the web-auth status the gate already loaded
 * (it never fetches by itself, so components and tests outside the gate get
 * the administrator).
 */
export function useMe(): Me {
  const status = useQuery({
    queryKey: queryKeys.webAuthStatus,
    queryFn: ({ signal }) => api.webAuth.status(signal),
    enabled: false,
  });
  return meOf(status.data?.user);
}

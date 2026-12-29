import { vi } from 'vitest';

export function channel(id: number, name: string) {
  return { id, name, isOwner: true, isFavorite: false, hasDatabase: true, type: 'channel' };
}

function respond(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
}

const ok = (data: unknown, extra: object = {}) => respond({ success: true, data, error: null, ...extra });
const failure = () => respond({ success: false, data: null, error: { code: 'x', message: 'Telegram is unreachable' } }, 500);

export function channelsServer() {
  const server = {
    channels: [channel(1, 'Music')],
    listFails: false,
    foldersFail: false,
    listRequests: [] as AbortSignal[],
    folderRequests: 0,
    favouriteFails: false,
    favouritesHeld: false,
    pendingFavourites: [] as (() => void)[],
    held: false,
    pending: [] as (() => void)[],
    hold() {
      server.held = true;
    },
    release() {
      server.held = false;
      server.pending.splice(0).forEach((send) => send());
    }
  };

  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url;
    const path = url.replace(/^https?:\/\/[^/]+/, '').split('?')[0];
    const method = init?.method ?? 'GET';

    if (path === '/api/v1/channels' && method === 'GET') {
      const signal = init?.signal ?? new AbortController().signal;
      server.listRequests.push(signal);
      const response = server.listFails ? failure() : ok([...server.channels], { page: { hasNext: false } });
      if (!server.held) return response;
      return new Promise<Response>((resolve, reject) => {
        server.pending.push(() => resolve(response));
        signal.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')));
      });
    }
    if (path === '/api/v1/channels/folders') {
      server.folderRequests++;
      if (server.foldersFail) return failure();
      return ok({ folders: [{ id: 5, title: 'Media', iconEmoji: null, channels: [...server.channels], channelCount: server.channels.length }], ungrouped: [] });
    }
    if (path.endsWith('/favorite')) {
      if (server.favouritesHeld) await new Promise<void>((resolve) => server.pendingFavourites.push(resolve));
      if (server.favouriteFails) return failure();
      const id = Number(path.split('/').at(-2));
      server.channels = server.channels.map((c) => (c.id === id ? { ...c, isFavorite: method === 'POST' } : c));
      return ok(null);
    }
    if (path.includes('join')) {
      server.channels.push(channel(2, 'Joined'));
      return ok(null);
    }
    if (path === '/api/v1/channels' && method === 'POST') {
      server.channels.push(channel(2, 'Joined'));
      return ok(channel(2, 'Joined'));
    }
    if (path.endsWith('/leave')) {
      server.channels = server.channels.filter((c) => c.id !== Number(path.split('/').at(-2)));
      return ok(null);
    }
    return failure();
  });

  return server;
}

import type { ApiChannelDto } from '@tfm/api-client';
import { describe, expect, it } from 'vitest';
import { inChannelTab } from './channelFilter';

const ch = (type: string, extra: Partial<ApiChannelDto> = {}): ApiChannelDto => ({
  id: 1, name: 'x', type, isOwner: false, isFavorite: false, isHidden: false, imageUrl: '', hasDatabase: false, ...extra
});

describe('channel tabs', () => {
  it('Groups lists the groups, with topics or not', () => {
    expect(inChannelTab(ch('group'), 'groups')).toBe(true);
    expect(inChannelTab(ch('group', { isForum: true }), 'groups')).toBe(true);
    expect(inChannelTab(ch('channel'), 'groups')).toBe(false);
    expect(inChannelTab(ch('chat'), 'groups')).toBe(false);
  });

  it('keeps the other tabs as they were', () => {
    expect(inChannelTab(ch('channel', { isOwner: true }), 'mine')).toBe(true);
    expect(inChannelTab(ch('channel', { isOwner: true }), 'shared')).toBe(false);
    expect(inChannelTab(ch('group', { isFavorite: true }), 'favourites')).toBe(true);
    expect(inChannelTab(ch('chat'), 'all')).toBe(true);
  });
});

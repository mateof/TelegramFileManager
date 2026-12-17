import type { LibraryChannelTopics } from '@tfm/api-client';

/** The selection after choosing the topics of a group: none chosen is the whole group, so it is not kept. */
export function withTopics(list: LibraryChannelTopics[], channelId: number, topics: number[]): LibraryChannelTopics[] {
  const others = list.filter((s) => s.channelId !== channelId);
  return topics.length === 0 ? others : [...others, { channelId, topics: [...new Set(topics)].sort((a, b) => a - b) }];
}

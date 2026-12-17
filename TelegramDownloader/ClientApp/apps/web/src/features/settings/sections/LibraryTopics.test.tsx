import type { ApiChannelDto, LibraryChannelTopics } from '@tfm/api-client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { api } from '@/lib/api';
import { withTopics } from '../model/libraryTopics';
import { LibraryTopics } from './LibraryTopics';

const group: ApiChannelDto = { id: 5, name: 'Familia', type: 'group', isOwner: false, isFavorite: false, isHidden: false, imageUrl: '', hasDatabase: true, isForum: true };
const date = new Date().toISOString();

function Harness({ onChange }: { onChange: (v: LibraryChannelTopics[]) => void }) {
  const [value, setValue] = useState<LibraryChannelTopics[]>([{ channelId: 9, topics: [3] }]);
  return (
    <LibraryTopics
      groups={[group]}
      value={value}
      onChange={(v) => {
        setValue(v);
        onChange(v);
      }}
    />
  );
}

afterEach(() => vi.restoreAllMocks());

describe('library topics', () => {
  it('keeps a group only while some of its topics are chosen', () => {
    expect(withTopics([], 5, [9, 7, 7])).toEqual([{ channelId: 5, topics: [7, 9] }]);
    expect(withTopics([{ channelId: 5, topics: [7] }, { channelId: 6, topics: [1] }], 5, [])).toEqual([{ channelId: 6, topics: [1] }]);
  });

  it('chooses the topics of a group the library scans', async () => {
    vi.spyOn(api.channels, 'topics').mockResolvedValue([
      { id: 7, title: 'Películas', color: '#ff93b2', lastMessageDate: date, isPinned: false, isClosed: false },
      { id: 1, title: 'General', color: '#6fb9f0', lastMessageDate: date, isPinned: false, isClosed: false }
    ]);
    const onChange = vi.fn();
    const user = userEvent.setup();
    render(
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <Harness onChange={onChange} />
      </QueryClientProvider>
    );

    const some = await screen.findByRole('radio', { name: 'Only some topics' });
    await vi.waitFor(() => expect(some).toBeEnabled());
    await user.click(some);
    expect(onChange).toHaveBeenLastCalledWith([{ channelId: 9, topics: [3] }, { channelId: 5, topics: [1, 7] }]);

    await user.click(screen.getByRole('checkbox', { name: 'General' }));
    expect(onChange).toHaveBeenLastCalledWith([{ channelId: 9, topics: [3] }, { channelId: 5, topics: [7] }]);
    expect(screen.getByRole('checkbox', { name: 'Películas' })).toBeDisabled(); // the last one stays

    await user.click(screen.getByRole('radio', { name: 'All the topics' }));
    expect(onChange).toHaveBeenLastCalledWith([{ channelId: 9, topics: [3] }]);
  });
});

import type { ApiChannelDto, LibraryChannelTopics } from '@tfm/api-client';
import { Checkbox, RadioGroup, Skeleton } from '@tfm/ui';
import { useQuery } from '@tanstack/react-query';
import { useId } from 'react';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { withTopics } from '../model/libraryTopics';

export interface LibraryTopicsProps {
  /** The indexed groups with topics the library may scan. */
  groups: ApiChannelDto[];
  value: LibraryChannelTopics[];
  onChange: (value: LibraryChannelTopics[]) => void;
}

/**
 * Groups with topics: the library scans the whole group, or only the topics
 * chosen (a group of films and series, and another one to chat).
 */
export function LibraryTopics({ groups, value, onChange }: LibraryTopicsProps) {
  if (groups.length === 0) return null;
  return (
    <div className="flex flex-col gap-1.5">
      <p className="text-xs font-medium text-fg">{t('Topics of the groups')}</p>
      <p className="text-xs text-fg-muted">{t('In a group with topics the library can scan only some of them. Refresh the group once so its files know their topic.')}</p>
      <ul className="flex flex-col gap-2">
        {groups.map((g) => (
          <GroupTopics
            key={g.id}
            group={g}
            chosen={value.find((s) => s.channelId === g.id)?.topics ?? []}
            onChange={(topics) => onChange(withTopics(value, g.id, topics))}
          />
        ))}
      </ul>
    </div>
  );
}

function GroupTopics({ group, chosen, onChange }: { group: ApiChannelDto; chosen: number[]; onChange: (topics: number[]) => void }) {
  const some = chosen.length > 0;
  const topics = useQuery({
    queryKey: ['chat', 'topics', String(group.id)],
    queryFn: ({ signal }) => api.channels.topics(group.id, signal),
    staleTime: 60_000
  });
  const baseId = useId();
  const toggle = (id: number, on: boolean) => onChange(on ? [...chosen, id] : chosen.filter((x) => x !== id));

  return (
    <li className="flex flex-col gap-2 rounded-xl border border-border p-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="truncate text-sm font-medium text-fg">{group.name}</span>
        <RadioGroup
          aria-label={t('Topics of {name}', { name: group.name })}
          value={some ? 'some' : 'all'}
          onValueChange={(mode) => {
            if (mode === 'all') onChange([]);
            // Starts with every topic ticked, to untick the ones left out
            else if (topics.data) onChange(topics.data.map((x) => x.id));
          }}
          options={[
            { value: 'all', label: t('All the topics') },
            { value: 'some', label: t('Only some topics'), disabled: !topics.data || topics.data.length === 0 }
          ]}
          orientation="horizontal"
        />
      </div>
      {some &&
        (topics.isPending ? (
          <Skeleton className="h-16" />
        ) : topics.isError ? (
          <p className="text-xs text-danger">{errorMessage(topics.error)}</p>
        ) : (
          <ul className="grid gap-1.5 sm:grid-cols-2">
            {topics.data.map((topic) => {
              const id = `${baseId}-${topic.id}`;
              return (
                <li key={topic.id}>
                  <label htmlFor={id} className="flex cursor-pointer items-center gap-2 text-sm text-fg-muted">
                    <Checkbox
                      id={id}
                      checked={chosen.includes(topic.id)}
                      // The last one stays: none ticked would be the whole group
                      disabled={chosen.length === 1 && chosen.includes(topic.id)}
                      onCheckedChange={(v) => toggle(topic.id, v === true)}
                    />
                    <span aria-hidden className="size-2.5 shrink-0 rounded-full" style={{ backgroundColor: topic.color }} />
                    <span className="truncate">{topic.title}</span>
                  </label>
                </li>
              );
            })}
          </ul>
        ))}
    </li>
  );
}

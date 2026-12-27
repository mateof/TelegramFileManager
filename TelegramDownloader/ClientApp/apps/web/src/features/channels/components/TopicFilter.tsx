import { useQuery } from '@tanstack/react-query';
import { Button, Select } from '@tfm/ui';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';

const ALL = 'all';

export interface TopicFilterProps {
  channelId: string;
  /** The topic shown; undefined = every file of the group. */
  value: number | undefined;
  onChange: (topicId: number | undefined) => void;
}

/** Narrows the index of a group with topics to the files of one of them. */
export function TopicFilter({ channelId, value, onChange }: TopicFilterProps) {
  const topics = useQuery({
    queryKey: ['chat', 'topics', channelId],
    queryFn: ({ signal }) => api.channels.topics(channelId, signal),
    staleTime: 60_000
  });
  const list = topics.data ?? [];
  const options = [
    { value: ALL, label: t('All topics') },
    ...list.map((topic) => ({
      value: String(topic.id),
      label: (
        <span className="flex min-w-0 items-center gap-2">
          <span aria-hidden className="size-2.5 shrink-0 rounded-full" style={{ backgroundColor: topic.color }} />
          <span className="truncate">{topic.title}</span>
        </span>
      )
    })),
    // Not in the list (still loading, or hidden): what is applied has to show anyway
    ...(value !== undefined && !list.some((topic) => topic.id === value) ? [{ value: String(value), label: `${t('Topic')} ${value}` }] : [])
  ];
  return (
    <div className="flex shrink-0 items-center gap-2 border-b border-border px-3 py-1.5 sm:px-4">
      <Select
        size="sm"
        className="w-full sm:max-w-xs"
        aria-label={t('Filter by topic')}
        value={value === undefined ? ALL : String(value)}
        onValueChange={(v) => onChange(v === ALL ? undefined : Number(v))}
        options={options}
      />
      {topics.isError && (
        <Button size="sm" variant="ghost" title={errorMessage(topics.error)} onClick={() => void topics.refetch()}>
          {t('Retry')}
        </Button>
      )}
    </div>
  );
}

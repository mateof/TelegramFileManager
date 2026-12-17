import type { ApiChatTopicDto } from '@tfm/api-client';
import { Button, EmptyState, Skeleton } from '@tfm/ui';
import { ChevronRight, Hash, Lock, MessagesSquare, Pin, TriangleAlert } from 'lucide-react';
import { Link } from 'react-router';
import { getLanguage, t } from '@/i18n';
import { errorMessage } from '@/lib/api';
import { formatRelative } from '@/lib/format';
import type { UseQueryResult } from '@tanstack/react-query';

export interface TopicListProps {
  topics: UseQueryResult<ApiChatTopicDto[]>;
  /** Link of a topic (`all` for every message of the group). */
  hrefOf: (topic: number | 'all') => string;
}

/** The topics of a group with topics, as in Telegram: each one opens its own messages. */
export function TopicList({ topics, hrefOf }: TopicListProps) {
  if (topics.isPending) {
    return (
      <div className="mx-auto flex w-full max-w-3xl flex-col gap-2 p-4 sm:p-6">
        {[0, 1, 2, 3].map((i) => (
          <Skeleton key={i} className="h-16 rounded-2xl" />
        ))}
      </div>
    );
  }
  if (topics.isError) {
    return (
      <EmptyState
        icon={<TriangleAlert />}
        title={t('Could not read the topics')}
        description={errorMessage(topics.error)}
        action={<Button onClick={() => void topics.refetch()}>{t('Retry')}</Button>}
      />
    );
  }

  const lang = getLanguage();
  return (
    <div className="min-h-0 flex-1 overflow-y-auto">
      <ul className="mx-auto flex w-full max-w-3xl flex-col gap-1 p-4 sm:p-6" aria-label={t('Topics')}>
        {topics.data.map((topic) => (
          <li key={topic.id}>
            <Link
              to={hrefOf(topic.id)}
              className="flex items-center gap-3 rounded-2xl px-3 py-3 outline-none transition-colors hover:bg-surface-2 focus-visible:ring-2 focus-visible:ring-ring"
            >
              <span
                aria-hidden
                className="flex size-10 shrink-0 items-center justify-center rounded-full text-base font-semibold text-white"
                style={{ backgroundColor: topic.color }}
              >
                {topic.id === 1 ? <Hash className="size-5" /> : topic.title.trim().slice(0, 1).toUpperCase()}
              </span>
              <span className="min-w-0 flex-1">
                <span className="flex items-center gap-1.5 font-medium text-fg">
                  <span className="truncate">{topic.title}</span>
                  {topic.isPinned && <Pin className="size-3.5 shrink-0 text-fg-muted" aria-label={t('Pinned')} />}
                  {topic.isClosed && <Lock className="size-3.5 shrink-0 text-fg-muted" aria-label={t('Closed')} />}
                </span>
                <span className="block truncate text-xs text-fg-subtle">{formatRelative(topic.lastMessageDate, lang)}</span>
              </span>
              <ChevronRight className="size-4 shrink-0 text-fg-subtle" aria-hidden />
            </Link>
          </li>
        ))}
        <li className="mt-2 border-t border-border pt-2">
          <Link
            to={hrefOf('all')}
            className="flex items-center gap-3 rounded-2xl px-3 py-3 text-sm text-fg-muted outline-none transition-colors hover:bg-surface-2 hover:text-fg focus-visible:ring-2 focus-visible:ring-ring"
          >
            <MessagesSquare className="size-5 shrink-0" aria-hidden />
            <span className="flex-1">{t('All the messages of the group')}</span>
            <ChevronRight className="size-4 shrink-0 text-fg-subtle" aria-hidden />
          </Link>
        </li>
      </ul>
    </div>
  );
}

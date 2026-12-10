import type { ApiLibraryListDto } from '@tfm/api-client';
import { Badge, Button, EmptyState, Skeleton } from '@tfm/ui';
import { ListPlus, ListVideo, Sparkles, TriangleAlert } from 'lucide-react';
import { useEffect, useState } from 'react';
import { Link } from 'react-router';
import { t } from '@/i18n';
import { errorMessage } from '@/lib/api';
import { PageHeader } from '@/shell/PageHeader';
import { LibraryImage } from '../components/LibraryImage';
import { LibraryNav } from '../components/LibraryChrome';
import { NewListDialog } from '../components/ListControls';
import '../library.css';
import { listName, useLists } from '../lists';

/** `/library/lists`: "Mi lista", the lists of the user and its smart lists. */
export default function LibraryListsPage() {
  const lists = useLists();
  const [creating, setCreating] = useState(false);

  useEffect(() => {
    document.title = `${t('Lists')} · TFM`;
  }, []);

  return (
    <div className="tfm-library mx-auto flex w-full max-w-[1600px] flex-col gap-5 p-4 sm:p-6 lg:p-8">
      <LibraryNav />
      <PageHeader
        title={t('Lists')}
        icon={<ListVideo />}
        description={t('Titles to watch later, lists of your own and smart lists.')}
        actions={
          <Button icon={<ListPlus />} onClick={() => setCreating(true)}>
            {t('New list')}
          </Button>
        }
      />
      {lists.isPending ? (
        <div className="grid grid-cols-[repeat(auto-fill,minmax(14rem,1fr))] gap-4">
          {Array.from({ length: 4 }, (_, i) => (
            <Skeleton key={i} className="aspect-[4/3] rounded-2xl" />
          ))}
        </div>
      ) : lists.isError ? (
        <EmptyState icon={<TriangleAlert />} title={t('Could not load the lists')} description={errorMessage(lists.error)} />
      ) : (
        <div className="grid grid-cols-[repeat(auto-fill,minmax(14rem,1fr))] gap-4">
          {lists.data.map((l) => (
            <ListCard key={l.id} list={l} />
          ))}
        </div>
      )}
      <NewListDialog open={creating} onClose={() => setCreating(false)} />
    </div>
  );
}

function ListCard({ list }: { list: ApiLibraryListDto }) {
  return (
    <Link
      to={`/library/lists/${encodeURIComponent(list.isWatchlist ? 'watchlist' : list.id)}`}
      className="group glass flex flex-col overflow-hidden rounded-2xl border border-border shadow-soft outline-none transition-transform hover:-translate-y-0.5 focus-visible:ring-2 focus-visible:ring-ring"
    >
      <div className="grid aspect-[16/9] grid-cols-4 gap-0.5 bg-surface-2">
        {list.posters.length === 0 ? (
          <div className="col-span-4 flex items-center justify-center text-fg-subtle">
            <ListVideo className="size-8" />
          </div>
        ) : (
          list.posters.map((p, i) => <LibraryImage key={i} src={p} alt="" size="w185" className="h-full w-full" />)
        )}
      </div>
      <div className="flex items-center gap-2 p-3">
        <div className="min-w-0 flex-1">
          <p className="truncate font-medium text-fg">{listName(list)}</p>
          <p className="text-xs text-fg-muted">{t('{count} titles', { count: list.count })}</p>
        </div>
        {list.kind === 'smart' && (
          <Badge tone="accent">
            <Sparkles className="size-3" /> {t('Smart')}
          </Badge>
        )}
      </div>
    </Link>
  );
}

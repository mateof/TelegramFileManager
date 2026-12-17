import type { ApiLibraryItemDto, ApiLibraryListDto } from '@tfm/api-client';
import { Button, confirm, Dialog, DialogContent, EmptyState, Field, IconButton, Input, Skeleton, Switch, toast } from '@tfm/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, ArrowRight, Filter, ListVideo, Pencil, Sparkles, Trash2, TriangleAlert, X } from 'lucide-react';
import { useEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { PageHeader } from '@/shell/PageHeader';
import { PosterCard } from '../components/Cards';
import { LibraryNav } from '../components/LibraryChrome';
import '../library.css';
import { browseLinkOf, filterSummary, listName, useList } from '../lists';

/** `/library/lists/:id`: the titles of a list (`watchlist` is "Mi lista"). */
export default function LibraryListPage() {
  const id = useParams()['id'] ?? '';
  const list = useList(id);
  const name = list.data ? listName(list.data) : t('List');

  useEffect(() => {
    document.title = `${name} · TFM`;
  }, [name]);

  return (
    <div className="tfm-library mx-auto flex w-full max-w-[1600px] flex-col gap-5 p-4 sm:p-6 lg:p-8">
      <LibraryNav />
      {list.isPending ? (
        <Skeleton className="h-16" />
      ) : list.isError ? (
        <EmptyState icon={<TriangleAlert />} title={t('Could not open the list')} description={errorMessage(list.error)} />
      ) : (
        <ListBody list={list.data} />
      )}
    </div>
  );
}

function ListBody({ list }: { list: ApiLibraryListDto }) {
  const qc = useQueryClient();
  const navigate = useNavigate();
  const [renaming, setRenaming] = useState(false);
  const items = list.items ?? [];
  const manual = list.kind === 'manual';
  const refresh = () => void qc.invalidateQueries({ queryKey: ['library'] });
  const onError = (error: unknown) => toast.error(t('Could not change the list'), { description: errorMessage(error) });

  const remove = useMutation({ mutationFn: (itemId: string) => api.library.removeFromList(list.id, itemId), onSuccess: refresh, onError });
  const reorder = useMutation({ mutationFn: (ids: string[]) => api.library.reorderList(list.id, ids), onSuccess: refresh, onError });
  const update = useMutation({ mutationFn: (removeWatched: boolean) => api.library.updateList(list.id, { removeWatched }), onSuccess: refresh, onError });
  const del = useMutation({
    mutationFn: () => api.library.deleteList(list.id),
    onSuccess: () => {
      toast.success(t('List deleted'));
      refresh();
      void navigate('/library/lists');
    },
    onError
  });

  const move = (index: number, by: number) => {
    const ids = items.map((i) => i.id);
    const [moved] = ids.splice(index, 1);
    ids.splice(Math.max(0, Math.min(ids.length, index + by)), 0, moved!);
    reorder.mutate(ids);
  };

  const askDelete = async () => {
    const ok = await confirm({ title: t('Delete the list "{name}"?', { name: list.name }), description: t('The titles stay in the library.'), confirmLabel: t('Delete'), destructive: true });
    if (ok) del.mutate();
  };

  const kindLabel = (k: string) => (k === 'movie' ? t('Movies') : k === 'documentary' ? t('Documentaries') : t('Series'));

  return (
    <>
      <PageHeader
        title={listName(list)}
        icon={list.kind === 'smart' ? <Sparkles /> : <ListVideo />}
        description={list.kind === 'smart' ? filterSummary(list.filter, kindLabel) : t('{count} titles', { count: list.count })}
        actions={
          <div className="flex flex-wrap items-center gap-2">
            {list.kind === 'smart' && (
              <Button variant="secondary" icon={<Filter />} asChild>
                <Link to={browseLinkOf(list.filter, list.id)}>{t('Change the filter')}</Link>
              </Button>
            )}
            {!list.isWatchlist && (
              <>
                <Button variant="secondary" icon={<Pencil />} onClick={() => setRenaming(true)}>
                  {t('Rename')}
                </Button>
                <Button variant="ghost" icon={<Trash2 />} loading={del.isPending} onClick={() => void askDelete()}>
                  {t('Delete')}
                </Button>
              </>
            )}
          </div>
        }
      />
      {manual && (
        <label className="flex items-center gap-3 text-sm text-fg-muted">
          <Switch checked={list.removeWatched} onCheckedChange={(v) => update.mutate(v)} aria-label={t('Movies leave the list once watched')} />
          {t('Movies leave the list once watched')}
        </label>
      )}
      {items.length === 0 ? (
        <EmptyState
          icon={<ListVideo />}
          title={t('Nothing here yet')}
          description={manual ? t('Add titles from their page with "My list" or "Add to a list".') : t('No title passes this filter now.')}
        />
      ) : (
        <div className="grid grid-cols-[repeat(auto-fill,minmax(8.5rem,1fr))] gap-x-4 gap-y-6 sm:grid-cols-[repeat(auto-fill,minmax(10rem,1fr))]">
          {items.map((item, i) => (
            <ListEntry
              key={item.id}
              item={item}
              manual={manual}
              first={i === 0}
              last={i === items.length - 1}
              onRemove={() => remove.mutate(item.id)}
              onMove={(by) => move(i, by)}
            />
          ))}
        </div>
      )}
      {renaming && <RenameDialog list={list} onClose={() => setRenaming(false)} />}
    </>
  );
}

function ListEntry({
  item,
  manual,
  first,
  last,
  onRemove,
  onMove
}: {
  item: ApiLibraryItemDto;
  manual: boolean;
  first: boolean;
  last: boolean;
  onRemove: () => void;
  onMove: (by: number) => void;
}) {
  return (
    <div className="group/entry relative">
      <PosterCard item={item} />
      {manual && (
        <div className="absolute inset-x-1 top-1 flex justify-between opacity-0 transition-opacity focus-within:opacity-100 group-hover/entry:opacity-100">
          <div className="flex gap-1">
            <IconButton size="xs" variant="secondary" label={t('Move before')} disabled={first} onClick={() => onMove(-1)}>
              <ArrowLeft />
            </IconButton>
            <IconButton size="xs" variant="secondary" label={t('Move after')} disabled={last} onClick={() => onMove(1)}>
              <ArrowRight />
            </IconButton>
          </div>
          <IconButton size="xs" variant="secondary" label={t('Take {title} out of the list', { title: item.title })} onClick={onRemove}>
            <X />
          </IconButton>
        </div>
      )}
    </div>
  );
}

function RenameDialog({ list, onClose }: { list: ApiLibraryListDto; onClose: () => void }) {
  const qc = useQueryClient();
  const [name, setName] = useState(list.name);
  const save = useMutation({
    mutationFn: () => api.library.updateList(list.id, { name: name.trim() }),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['library'] });
      onClose();
    }
  });
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent
        title={t('Rename the list')}
        footer={
          <Button loading={save.isPending} disabled={!name.trim()} onClick={() => save.mutate()}>
            {t('Save')}
          </Button>
        }
      >
        <Field label={t('Name')} error={save.isError ? errorMessage(save.error) : undefined}>
          {({ id }) => <Input id={id} value={name} autoFocus maxLength={60} onChange={(e) => setName(e.target.value)} />}
        </Field>
      </DialogContent>
    </Dialog>
  );
}

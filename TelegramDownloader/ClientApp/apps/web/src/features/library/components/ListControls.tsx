import type { ApiLibraryItemDetailDto, LibraryListFilter, LibraryListKind } from '@tfm/api-client';
import {
  Button,
  Dialog,
  DialogContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  Field,
  Input,
  SegmentedControl,
  Switch,
  toast
} from '@tfm/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Bookmark, BookmarkCheck, Check, ListPlus } from 'lucide-react';
import { useState } from 'react';
import { useNavigate } from 'react-router';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { useListActions, useLists, WATCHLIST } from '../lists';

/** Adds the title to "Mi lista" or takes it out. */
export function WatchlistButton({ item, className }: { item: ApiLibraryItemDetailDto; className?: string }) {
  const { add, remove } = useListActions();
  const inList = item.inWatchlist === true;
  const busy = add.isPending || remove.isPending;
  return (
    <Button
      size="lg"
      variant="secondary"
      loading={busy}
      aria-pressed={inList}
      onClick={() => (inList ? remove : add).mutate({ listId: WATCHLIST, itemId: item.id })}
      className={className}
    >
      {inList ? <BookmarkCheck /> : <Bookmark />}
      {inList ? t('In my list') : t('My list')}
    </Button>
  );
}

/** Items of a dropdown menu: the manual lists of the user, to put the title in or take it out. */
export function AddToListItems({ item, onNewList }: { item: ApiLibraryItemDetailDto; onNewList: () => void }) {
  const lists = useLists();
  const { add, remove } = useListActions();
  const mine = (lists.data ?? []).filter((l) => l.kind === 'manual' && !l.isWatchlist);
  const inLists = new Set(item.inLists ?? []);
  return (
    <>
      <DropdownMenuSeparator />
      <DropdownMenuLabel>{t('Lists')}</DropdownMenuLabel>
      {mine.map((l) => {
        const has = inLists.has(l.id);
        return (
          <DropdownMenuItem key={l.id} onSelect={() => (has ? remove : add).mutate({ listId: l.id, itemId: item.id })}>
            {has ? <Check /> : <span className="size-4" />}
            {l.name}
          </DropdownMenuItem>
        );
      })}
      <DropdownMenuItem onSelect={onNewList}>
        <ListPlus /> {t('New list...')}
      </DropdownMenuItem>
    </>
  );
}

/**
 * Creates a list. With `filter` it is a smart list of those filters; with
 * `itemId` the title goes into the new (manual) list.
 */
export function NewListDialog({
  open,
  onClose,
  filter,
  itemId
}: {
  open: boolean;
  onClose: () => void;
  filter?: LibraryListFilter;
  itemId?: string;
}) {
  const qc = useQueryClient();
  const navigate = useNavigate();
  const [name, setName] = useState('');
  const [kind, setKind] = useState<LibraryListKind>(filter ? 'smart' : 'manual');
  const [removeWatched, setRemoveWatched] = useState(false);
  const create = useMutation({
    mutationFn: async () => {
      const list = await api.library.createList({ name: name.trim(), kind, filter: kind === 'smart' ? (filter ?? {}) : undefined, removeWatched });
      if (itemId && kind === 'manual') await api.library.addToList(list.id, itemId);
      return list;
    },
    onSuccess: (list) => {
      toast.success(t('List created'));
      void qc.invalidateQueries({ queryKey: ['library'] });
      setName('');
      onClose();
      if (!itemId) void navigate(`/library/lists/${encodeURIComponent(list.id)}`);
    }
  });

  return (
    <Dialog open={open} onOpenChange={(o) => !o && onClose()}>
      <DialogContent
        title={filter ? t('Save as a smart list') : t('New list')}
        description={
          kind === 'smart'
            ? t('A smart list keeps the titles that pass its filter, always up to date.')
            : t('Add titles to it from their page.')
        }
        footer={
          <Button loading={create.isPending} disabled={!name.trim()} onClick={() => create.mutate()}>
            {t('Create')}
          </Button>
        }
      >
        <div className="flex flex-col gap-4">
          <Field label={t('Name')} error={create.isError ? errorMessage(create.error) : undefined}>
            {({ id }) => <Input id={id} value={name} autoFocus maxLength={60} onChange={(e) => setName(e.target.value)} />}
          </Field>
          {!filter && !itemId && (
            <SegmentedControl<LibraryListKind>
              value={kind}
              onValueChange={setKind}
              aria-label={t('Kind of list')}
              options={[
                { value: 'manual', label: t('By hand') },
                { value: 'smart', label: t('Smart') }
              ]}
            />
          )}
          {kind === 'manual' && (
            <label className="flex items-center justify-between gap-3 text-sm">
              {t('Movies leave the list once watched')}
              <Switch checked={removeWatched} onCheckedChange={setRemoveWatched} aria-label={t('Movies leave the list once watched')} />
            </label>
          )}
        </div>
      </DialogContent>
    </Dialog>
  );
}

import { Button, cn, Dialog, DialogContent, Input, Sheet, SheetContent, useMediaQuery } from '@tfm/ui';
import { useMemo, useRef, useState, type ReactNode } from 'react';
import { isValidName } from '../core/paths';
import { useFileManager, type FileManagerController, type UseFileManagerOptions } from '../hooks/useFileManager';
import type { EntryDescription, FileAction, FileEntry } from '../types';
import { createBuiltinActions } from './builtinActions';
import { FileManagerUiContext, useFileManagerUi, type FileManagerUi } from './context';
import { DetailsPanel } from './DetailsPanel';
import { FolderTree } from './FolderTree';
import { ItemsView } from './ItemsView';
import { ClipboardBanner, SelectionBar } from './SelectionBar';
import { defaultStrings, type FileManagerStrings, fmt } from './strings';
import { Toolbar } from './Toolbar';
import { UploadPanel } from './UploadPanel';

export interface FileManagerViewProps {
  /** Extra actions (download to server, share...). */
  actions?: FileAction[];
  /** Ids of built-in actions to hide (`fm:open`, `fm:download`, `fm:cut`, `fm:copy`, `fm:paste`, `fm:rename`, `fm:delete`, `fm:details`...). */
  hiddenActions?: string[];
  strings?: Partial<FileManagerStrings>;
  /** Locale of dates (default: the browser's). */
  locale?: string;
  /** Icon of the root in the breadcrumb and the tree. */
  rootIcon?: ReactNode;
  /** Offer the folder tree (desktop, lg+). Default true. */
  tree?: boolean;
  defaultShowTree?: boolean;
  defaultShowDetails?: boolean;
  /** Small thumbnails in the list/details views (the grid always shows them). Default true. */
  thumbnails?: boolean;
  /** With a mouse, open folders with a single click (Ctrl/Shift+click and the checkbox still select). Default true. */
  singleClickFolders?: boolean;
  /** Content above the toolbar (page header...). */
  header?: ReactNode;
  /** Extra toolbar content (right side). */
  toolbarExtra?: ReactNode;
  /** Extra content of the details panel for the entries it shows. */
  renderDetails?(entries: FileEntry[]): ReactNode;
  /**
   * Extra details of an entry shown in the listing (subtitle, facts, badge).
   * `entries` is the current listing. Called on every render of a row: keep it cheap.
   */
  describeEntry?(entry: FileEntry, entries: FileEntry[]): EntryDescription | undefined;
  className?: string;
}

function NewFolderDialog({ open, onOpenChange }: { open: boolean; onOpenChange(open: boolean): void }) {
  const { fm, strings } = useFileManagerUi();
  const [name, setName] = useState('');
  const [busy, setBusy] = useState(false);
  const valid = isValidName(name);
  const submit = async () => {
    if (!valid) return;
    setBusy(true);
    try {
      await fm.createFolder(name);
      onOpenChange(false);
      setName('');
    } catch {
      // reported through onError
    } finally {
      setBusy(false);
    }
  };
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent
        size="sm"
        title={strings.newFolder}
        footer={
          <>
            <Button variant="secondary" onClick={() => onOpenChange(false)}>
              {strings.cancel}
            </Button>
            <Button onClick={() => void submit()} disabled={!valid} loading={busy}>
              {strings.create}
            </Button>
          </>
        }
      >
        <form
          onSubmit={(e) => {
            e.preventDefault();
            void submit();
          }}
        >
          <Input autoFocus value={name} onChange={(e) => setName(e.target.value)} placeholder={strings.newFolderName} aria-label={strings.newFolderName} />
        </form>
      </DialogContent>
    </Dialog>
  );
}

/** Asks what to do with the files to upload whose name is already in the folder. */
function UploadConflictDialog() {
  const { fm, strings } = useFileManagerUi();
  const { conflict, resolveConflict } = fm.uploads;
  const onlyExisting = !!conflict && conflict.files.every((f) => conflict.existing.includes(f.name));
  return (
    <Dialog open={!!conflict} onOpenChange={(open) => !open && resolveConflict('cancel')}>
      <DialogContent
        size="md"
        title={strings.uploadConflictTitle}
        description={conflict ? fmt(strings.uploadConflictText, { count: conflict.existing.length, total: conflict.files.length }) : undefined}
        footer={
          <>
            <Button variant="secondary" onClick={() => resolveConflict('cancel')}>
              {strings.cancel}
            </Button>
            {!onlyExisting && (
              <Button variant="secondary" onClick={() => resolveConflict('skip')}>
                {strings.uploadSkipExisting}
              </Button>
            )}
            <Button variant="secondary" onClick={() => resolveConflict('overwrite')}>
              {strings.uploadOverwrite}
            </Button>
            <Button onClick={() => resolveConflict('rename')}>{strings.uploadKeepBoth}</Button>
          </>
        }
      >
        <ul className="max-h-48 overflow-y-auto rounded-lg border border-border bg-surface-2/40 py-1 text-xs">
          {conflict?.existing.map((name) => (
            <li key={name} className="truncate px-2.5 py-1" title={name}>
              {name}
            </li>
          ))}
        </ul>
      </DialogContent>
    </Dialog>
  );
}

/** Default UI around a controller from {@link useFileManager}. */
export function FileManagerView({
  fm,
  actions,
  hiddenActions,
  strings: stringOverrides,
  locale,
  rootIcon,
  tree = true,
  defaultShowTree = false,
  defaultShowDetails = false,
  thumbnails = true,
  singleClickFolders = true,
  header,
  toolbarExtra,
  renderDetails,
  describeEntry,
  className
}: FileManagerViewProps & { fm: FileManagerController }) {
  const isDesktop = useMediaQuery('(min-width: 768px)');
  const isMobile = !isDesktop;
  const strings = useMemo(() => ({ ...defaultStrings, ...stringOverrides }), [stringOverrides]);
  const [showTree, setShowTree] = useState(defaultShowTree);
  const [showDetails, setShowDetails] = useState(defaultShowDetails);
  const [mobileDetails, setMobileDetails] = useState(false);
  const [newFolderOpen, setNewFolderOpen] = useState(false);
  const [dragging, setDragging] = useState<FileEntry[] | null>(null);
  const [dropTargetId, setDropTargetId] = useState<string | null>(null);
  const [fileInput, setFileInput] = useState<HTMLInputElement | null>(null);
  const [uploadTarget, setUploadTarget] = useState<string | undefined>(undefined);
  const lastClick = useRef<{ entry: FileEntry; opened: boolean; at: number } | null>(null);

  // Ctrl+Shift+N from the keyboard handler of the controller
  const [seenNewFolderToken, setSeenNewFolderToken] = useState(fm.newFolderToken);
  if (fm.newFolderToken !== seenNewFolderToken) {
    setSeenNewFolderToken(fm.newFolderToken);
    setNewFolderOpen(true);
  }

  // Details asked from the menu of an entry, selected or not; the selection takes over as soon as it changes
  const [detailsOf, setDetailsOf] = useState<{ entries: FileEntry[]; ids: ReadonlySet<string>; path: string } | null>(null);
  if (detailsOf && (detailsOf.ids !== fm.selection.ids || detailsOf.path !== fm.path)) setDetailsOf(null);
  const current = new Map(detailsOf ? fm.entries.map((e) => [e.id, e]) : []);
  const detailed = detailsOf ? detailsOf.entries.map((e) => current.get(e.id) ?? e) : fm.selection.entries;
  const openDetails = (entries: FileEntry[]) => {
    setDetailsOf({ entries, ids: fm.selection.ids, path: fm.path });
    if (isMobile) setMobileDetails(true);
    else setShowDetails(true);
  };
  const closeDetails = () => {
    setDetailsOf(null);
    if (isMobile) setMobileDetails(false);
    else setShowDetails(false);
  };
  const requestUpload = (targetPath?: string) => {
    setUploadTarget(targetPath);
    fileInput?.click();
  };

  const builtins = createBuiltinActions(fm, strings, {
      requestNewFolder: () => setNewFolderOpen(true),
      requestUpload: () => requestUpload(),
      openDetails
    }).filter((a) => !hiddenActions?.includes(a.id));
  const allActions = [...builtins, ...(actions ?? []).map((a) => (a.group ? a : { ...a, group: 'b-app' }))];

  const ui: FileManagerUi = {
    fm,
    strings,
    actions: allActions,
    describe: (entry) => describeEntry?.(entry, fm.entries),
    locale,
    isMobile,
    thumbnails,
    singleClickFolders,
    rememberClick: (entry, opened) => {
      lastClick.current = { entry, opened, at: Date.now() };
    },
    recentClick: (ms) => (lastClick.current && Date.now() - lastClick.current.at < ms ? lastClick.current : null),
    openDetails,
    requestNewFolder: () => setNewFolderOpen(true),
    requestUpload,
    dragging,
    setDragging,
    dropTargetId,
    setDropTargetId
  };

  const details = (
    <DetailsPanel entries={detailed} onClose={closeDetails} className="h-full">
      {renderDetails?.(detailed)}
    </DetailsPanel>
  );

  return (
    <FileManagerUiContext.Provider value={ui}>
      <div className={cn('relative flex h-full min-h-0 flex-col overflow-hidden', className)}>
        {header}
        <Toolbar
          rootIcon={rootIcon}
          showTree={showTree}
          onToggleTree={tree ? () => setShowTree((v) => !v) : undefined}
          showDetails={showDetails}
          onToggleDetails={() => (showDetails ? closeDetails() : setShowDetails(true))}
          extra={toolbarExtra}
        />
        {!isMobile && <SelectionBar />}
        <ClipboardBanner />
        <div className="flex min-h-0 flex-1">
          {tree && showTree && !isMobile && <FolderTree rootIcon={rootIcon} className="hidden w-60 shrink-0 border-r border-border lg:block" />}
          <ItemsView />
          {showDetails && !isMobile && <div className="hidden w-80 shrink-0 border-l border-border md:flex md:flex-col">{details}</div>}
        </div>
        {isMobile && <SelectionBar />}
        <div className={cn('pointer-events-none absolute right-3 z-30 flex justify-end', isMobile ? 'bottom-20' : 'bottom-3')}>
          <UploadPanel className="pointer-events-auto" />
        </div>
        <NewFolderDialog open={newFolderOpen} onOpenChange={setNewFolderOpen} />
        <UploadConflictDialog />
        {isMobile && (
          <Sheet open={mobileDetails} onOpenChange={(open) => !open && closeDetails()}>
            <SheetContent side="bottom" title={strings.details} hideHeader>
              {details}
            </SheetContent>
          </Sheet>
        )}
        <input
          ref={setFileInput}
          type="file"
          multiple
          hidden
          tabIndex={-1}
          aria-hidden
          onChange={(e) => {
            const files = Array.from(e.target.files ?? []);
            if (files.length) fm.uploads.add(files, uploadTarget);
            e.target.value = '';
          }}
        />
      </div>
    </FileManagerUiContext.Provider>
  );
}

export type FileManagerProps = UseFileManagerOptions & FileManagerViewProps;

/** Complete file manager: `useFileManager(options)` + the default UI. */
export function FileManager(props: FileManagerProps) {
  const fm = useFileManager(props);
  return <FileManagerView {...props} fm={fm} />;
}

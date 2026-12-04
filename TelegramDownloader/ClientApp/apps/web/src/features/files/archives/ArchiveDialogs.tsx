import { isApiError, type ArchiveFormat, type ArchiveLevel, type ArchiveOverwrite } from '@tfm/api-client';
import { Button, Checkbox, Dialog, DialogContent, Field, Input, Select, Spinner, Switch, toast } from '@tfm/ui';
import { useQuery } from '@tanstack/react-query';
import { File, FileArchive, Folder, Lock, PackageOpen } from 'lucide-react';
import { useState } from 'react';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { formatBytes } from '@/lib/format';
import { archiveBaseName } from './archiveNames';
import { archiveErrorText } from './archiveText';
import { startCompress, startExtract } from './archiveTracker';

export interface ExtractTarget {
  /** Archive path relative to the local root (any volume of a set). */
  path: string;
  name: string;
}

export interface CompressTarget {
  /** Items of one folder, relative to the local root. */
  paths: string[];
  /** Name proposed for the archive (without extension). */
  defaultName: string;
}

const ENTRIES_SHOWN = 200;

/** What the archive contains, loaded when the dialog opens (and again with a password). */
function ArchiveContents({ path, password }: { path: string; password: string }) {
  const { data, error, isLoading } = useQuery({
    queryKey: ['archive-entries', path, password],
    queryFn: ({ signal }) => api.archives.entries({ path, password: password || null, maxEntries: ENTRIES_SHOWN }, signal),
    retry: false,
    staleTime: 60_000
  });
  if (isLoading)
    return (
      <div className="flex h-24 items-center justify-center">
        <Spinner />
      </div>
    );
  if (error) {
    const code = isApiError(error) ? (error.code as Parameters<typeof archiveErrorText>[0]) : null;
    const message = code === 'password_required' ? t('Write the password to see what it contains.') : archiveErrorText(code, errorMessage(error));
    return <p className="rounded-lg bg-surface-2/60 p-3 text-xs text-fg-muted">{message}</p>;
  }
  if (!data) return null;
  return (
    <div className="flex flex-col gap-1.5">
      <p className="text-xs text-fg-muted">
        {[
          data.format.toUpperCase(),
          t('{count} files', { count: data.fileCount }),
          formatBytes(data.totalSize),
          data.volumeCount > 1 ? t('{count} volumes', { count: data.volumeCount }) : null
        ]
          .filter(Boolean)
          .join(' · ')}
        {data.isEncrypted && <Lock className="ml-1.5 inline size-3.5 align-[-2px]" aria-label={t('Protected with a password')} />}
      </p>
      <ul aria-label={t('Contents')} className="max-h-48 overflow-y-auto rounded-lg border border-border bg-surface-2/40 py-1 text-xs">
        {data.entries.map((e) => (
          <li key={e.path} className="flex items-center gap-2 px-2.5 py-1">
            {e.isDirectory ? <Folder className="size-3.5 shrink-0 text-fg-subtle" /> : <File className="size-3.5 shrink-0 text-fg-subtle" />}
            <span className="min-w-0 flex-1 truncate" title={e.path}>
              {e.path}
            </span>
            {!e.isDirectory && <span className="shrink-0 tabular-nums text-fg-subtle">{formatBytes(e.size)}</span>}
          </li>
        ))}
        {data.truncated && (
          <li className="px-2.5 py-1 text-fg-subtle">{t('and {count} more', { count: data.fileCount + data.folderCount - data.entries.length })}</li>
        )}
      </ul>
    </div>
  );
}

export function ExtractDialog({ target, onClose }: { target: ExtractTarget | null; onClose(): void }) {
  const [intoFolder, setIntoFolder] = useState(true);
  const [overwrite, setOverwrite] = useState<ArchiveOverwrite>('rename');
  const [password, setPassword] = useState('');
  const [listedWith, setListedWith] = useState('');
  const [deleteArchive, setDeleteArchive] = useState(false);
  const [busy, setBusy] = useState(false);
  const base = target ? archiveBaseName(target.name) : '';

  const close = () => {
    setPassword('');
    setListedWith('');
    onClose();
  };

  const submit = async () => {
    if (!target) return;
    setBusy(true);
    try {
      await startExtract({ path: target.path, intoFolder, overwrite, password: password || null, deleteArchive });
      close();
    } catch (error) {
      toast.error(t('Could not start the extraction'), { description: errorMessage(error) });
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open={!!target} onOpenChange={(o) => !o && close()}>
      <DialogContent
        size="md"
        title={t('Extract')}
        description={target?.name}
        footer={
          <>
            <Button variant="secondary" onClick={close}>
              {t('Cancel')}
            </Button>
            <Button icon={<PackageOpen />} loading={busy} onClick={() => void submit()}>
              {t('Extract')}
            </Button>
          </>
        }
      >
        {target && (
          <div className="flex flex-col gap-4">
            <ArchiveContents path={target.path} password={listedWith} />
            <Switch
              checked={intoFolder}
              onCheckedChange={setIntoFolder}
              label={t('Into a new folder')}
              description={intoFolder ? t('The files go to the folder "{name}", next to the archive.', { name: base }) : t('The files go next to the archive.')}
            />
            <Field label={t('Files that already exist')}>
              {({ id }) => (
                <Select<ArchiveOverwrite>
                  id={id}
                  value={overwrite}
                  onValueChange={setOverwrite}
                  options={[
                    { value: 'rename', label: t('Keep both (rename the new one)') },
                    { value: 'skip', label: t('Skip them') },
                    { value: 'overwrite', label: t('Overwrite them') }
                  ]}
                />
              )}
            </Field>
            <Field label={t('Password')} hint={t('Only for protected archives.')}>
              {({ id }) => (
                <div className="flex gap-2">
                  <Input
                    id={id}
                    type="password"
                    autoComplete="off"
                    value={password}
                    onChange={(e) => setPassword(e.target.value)}
                    className="flex-1"
                  />
                  <Button variant="secondary" disabled={!password || password === listedWith} onClick={() => setListedWith(password)}>
                    {t('See contents')}
                  </Button>
                </div>
              )}
            </Field>
            <Checkbox
              checked={deleteArchive}
              onCheckedChange={(v) => setDeleteArchive(v === true)}
              label={t('Delete the archive when everything is extracted')}
            />
          </div>
        )}
      </DialogContent>
    </Dialog>
  );
}

const FORMAT_LABELS: Record<ArchiveFormat, string> = { zip: 'ZIP', '7z': '7z', 'tar.gz': 'TAR.GZ' };

export function CompressDialog({ target, onClose }: { target: CompressTarget | null; onClose(): void }) {
  const { data: info } = useQuery({ queryKey: ['archive-info'], queryFn: ({ signal }) => api.archives.info(signal), staleTime: Infinity });
  const [name, setName] = useState<string | null>(null);
  const [format, setFormat] = useState<ArchiveFormat>('zip');
  const [level, setLevel] = useState<ArchiveLevel>('normal');
  const [busy, setBusy] = useState(false);
  const value = name ?? target?.defaultName ?? '';
  const formats = info?.createFormats ?? ['zip', 'tar.gz'];

  const close = () => {
    setName(null);
    onClose();
  };

  const submit = async () => {
    if (!target) return;
    setBusy(true);
    try {
      await startCompress({ paths: target.paths, name: value.trim() || null, format, level });
      close();
    } catch (error) {
      toast.error(t('Could not start the compression'), { description: errorMessage(error) });
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open={!!target} onOpenChange={(o) => !o && close()}>
      <DialogContent
        size="sm"
        title={t('Compress')}
        description={target && target.paths.length > 1 ? t('{count} items', { count: target.paths.length }) : target?.paths[0]?.split('/').pop()}
        footer={
          <>
            <Button variant="secondary" onClick={close}>
              {t('Cancel')}
            </Button>
            <Button icon={<FileArchive />} loading={busy} disabled={!value.trim()} onClick={() => void submit()}>
              {t('Compress')}
            </Button>
          </>
        }
      >
        <div className="flex flex-col gap-4">
          <Field label={t('Archive name')} hint={t('It is saved in the same folder.')}>
            {({ id }) => <Input id={id} value={value} onChange={(e) => setName(e.target.value)} trailing={<span className="text-xs text-fg-subtle">.{format}</span>} />}
          </Field>
          <Field label={t('Format')} hint={info && !info.sevenZipAvailable ? t('7z needs 7-Zip on the server.') : undefined}>
            {({ id }) => (
              <Select<ArchiveFormat> id={id} value={format} onValueChange={setFormat} options={formats.map((f) => ({ value: f, label: FORMAT_LABELS[f] ?? f }))} />
            )}
          </Field>
          <Field label={t('Compression')}>
            {({ id }) => (
              <Select<ArchiveLevel>
                id={id}
                value={level}
                onValueChange={setLevel}
                options={[
                  { value: 'fastest', label: t('Fastest') },
                  { value: 'normal', label: t('Normal') },
                  { value: 'maximum', label: t('Maximum (slower)') }
                ]}
              />
            )}
          </Field>
        </div>
      </DialogContent>
    </Dialog>
  );
}

/** Both dialogs of the local files page (lazy chunk). */
export default function ArchiveDialogs({
  extract,
  compress,
  onCloseExtract,
  onCloseCompress
}: {
  extract: ExtractTarget | null;
  compress: CompressTarget | null;
  onCloseExtract(): void;
  onCloseCompress(): void;
}) {
  return (
    <>
      <ExtractDialog target={extract} onClose={onCloseExtract} />
      <CompressDialog target={compress} onClose={onCloseCompress} />
    </>
  );
}

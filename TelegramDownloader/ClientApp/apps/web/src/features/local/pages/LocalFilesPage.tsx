import { baseName, FileManager, parentPath, type FileAction, type FileEntry } from '@tfm/file-manager';
import { CloudUpload, FileArchive, HardDrive, PackageOpen } from 'lucide-react';
import { lazy, Suspense, useMemo, useState } from 'react';
import type { CompressTarget, ExtractTarget } from '@/features/files/archives/ArchiveDialogs';
import { isArchiveName } from '@/features/files/archives/archiveNames';
import { ARCHIVES_FEATURE } from '@/features/files/archives/archiveStore';
import { dtoOf } from '@/features/files/entries';
import { confirmDelete, fmLocale, reportError, reportSuccess } from '@/features/files/fileManagerOptions';
import { useEntryDescriber } from '@/features/files/describeEntry';
import { mediaActions, openMedia, type MediaSource } from '@/features/files/media';
import { localRel } from '@/features/files/local';
import { fileManagerStrings } from '@/features/files/strings';
import { useRoutePath } from '@/features/files/useRoutePath';
import { getLanguage, t } from '@/i18n';
import { api } from '@/lib/api';
import { useServerFeature } from '@/lib/useServerFeature';
import { PageHeader } from '@/shell/PageHeader';
import { useUi } from '@/stores/ui';
import { UploadToTelegramDialog } from '../components/UploadToTelegramDialog';
import { createLocalProvider } from '../lib/localProvider';

const strings = fileManagerStrings();
const ArchiveDialogs = lazy(() => import('@/features/files/archives/ArchiveDialogs'));

/** Proposed archive name: the item's (without extension), or the folder's for several. */
function compressName(entries: FileEntry[], currentPath: string): string {
  if (entries.length === 1) {
    const e = entries[0];
    const dot = e.name.lastIndexOf('.');
    return e.kind === 'file' && dot > 0 ? e.name.slice(0, dot) : e.name;
  }
  return baseName(currentPath) || t('Archive');
}

/** `/local/*`: the server local files (download target, upload source). */
export default function LocalFilesPage() {
  const [path, setPath] = useRoutePath('/local');
  const singleClickFolders = useUi((s) => s.singleClickFolders);
  const [uploading, setUploading] = useState<FileEntry[] | null>(null);
  const provider = useMemo(() => createLocalProvider(t('Local files')), []);
  const describeEntry = useEntryDescriber();
  const archives = useServerFeature(ARCHIVES_FEATURE);
  const [extracting, setExtracting] = useState<ExtractTarget | null>(null);
  const [compressing, setCompressing] = useState<CompressTarget | null>(null);

  const source: MediaSource = useMemo(
    () => ({
      local: true,
      sourceName: t('Local files'),
      inlineUrl: (e) => dtoOf(e).contentUrl ?? api.local.inlineUrl(e.id),
      downloadUrl: (e) => api.local.downloadUrl(e.id)
    }),
    []
  );

  const actions = useMemo<FileAction[]>(
    () => [
      {
        id: 'tfm:upload-telegram',
        label: t('Upload to Telegram'),
        icon: <CloudUpload />,
        group: 'a-open',
        order: 12,
        run: (entries) => setUploading(entries)
      },
      {
        id: 'tfm:upload-telegram-folder',
        label: t('Upload this folder to Telegram'),
        icon: <CloudUpload />,
        selection: 'none',
        placement: ['toolbar', 'context'],
        when: (_e, ctx) => ctx.currentPath !== '/',
        run: (_e, ctx) =>
          setUploading([
            { id: localRel(ctx.currentPath), name: baseName(ctx.currentPath), kind: 'folder', path: ctx.currentPath, parentPath: parentPath(ctx.currentPath) }
          ])
      },
      {
        id: 'tfm:extract',
        label: t('Extract...'),
        icon: <PackageOpen />,
        group: 'b-archive',
        order: 10,
        selection: 'single',
        when: (entries) => archives && entries[0]?.kind === 'file' && isArchiveName(entries[0].name),
        run: (entries) => setExtracting({ path: entries[0].id, name: entries[0].name })
      },
      {
        id: 'tfm:compress',
        label: t('Compress...'),
        icon: <FileArchive />,
        group: 'b-archive',
        order: 11,
        when: () => archives,
        run: (entries, ctx) => setCompressing({ paths: entries.map((e) => e.id), defaultName: compressName(entries, ctx.currentPath) })
      },
      ...mediaActions(source)
    ],
    [source, archives]
  );

  return (
    <div className="flex h-full min-h-0 flex-col">
      <PageHeader title={t('Local files')} description={t('Files stored on the server.')} icon={<HardDrive />} className="px-3 pt-3 sm:px-4 [&_p]:hidden sm:[&_p]:block" />
      <FileManager
        singleClickFolders={singleClickFolders}
        provider={provider}
        path={path}
        onPathChange={setPath}
        actions={actions}
        strings={strings}
        locale={fmLocale(getLanguage())}
        rootIcon={<HardDrive />}
        confirmDelete={(entries) => confirmDelete(entries)}
        onError={reportError}
        onSuccess={reportSuccess}
        onOpen={(entry, fm) => openMedia(entry, fm.entries, source)}
        describeEntry={describeEntry}
        className="mt-2 flex-1"
      />
      <UploadToTelegramDialog entries={uploading} onClose={() => setUploading(null)} />
      {(extracting || compressing) && (
        <Suspense fallback={null}>
          <ArchiveDialogs
            extract={extracting}
            compress={compressing}
            onCloseExtract={() => setExtracting(null)}
            onCloseCompress={() => setCompressing(null)}
          />
        </Suspense>
      )}
    </div>
  );
}

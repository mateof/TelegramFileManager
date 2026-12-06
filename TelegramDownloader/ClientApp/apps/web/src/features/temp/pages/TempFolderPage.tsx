import type { TempFolderSection } from '@tfm/api-client';
import { FileManager } from '@tfm/file-manager';
import { Button, confirm, Skeleton, toast } from '@tfm/ui';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Eraser, FolderClock, RefreshCw } from 'lucide-react';
import { useMemo, useState } from 'react';
import { dtoOf } from '@/features/files/entries';
import { confirmDelete, fmLocale, reportError, reportSuccess } from '@/features/files/fileManagerOptions';
import { useEntryDescriber } from '@/features/files/describeEntry';
import { mediaActions, openMedia, type MediaSource } from '@/features/files/media';
import { fileManagerStrings } from '@/features/files/strings';
import { useRoutePath } from '@/features/files/useRoutePath';
import { createLocalProvider } from '@/features/local/lib/localProvider';
import { getLanguage, t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { formatBytes } from '@/lib/format';
import { PageHeader } from '@/shell/PageHeader';
import { useUi } from '@/stores/ui';
import { createRootedProvider } from '../lib/rootedProvider';

const strings = fileManagerStrings();
/** The temporary folder, as a path of the local files. */
const TEMP_ROOT = '/temp';
const summaryKey = ['local', 'temp-summary'] as const;

function sectionLabel(s: TempFolderSection): string {
  if (s.id === 'cache') return t('Playback cache');
  if (s.id === 'transcoded') return t('Transcoded audio');
  if (s.id === 'strm') return t('STRM exports');
  return t('Other');
}

/** What the folder holds, by section, and the button that empties the playback cache. */
function Summary({ onCleared }: { onCleared: () => void }) {
  const qc = useQueryClient();
  const summary = useQuery({ queryKey: summaryKey, queryFn: ({ signal }) => api.local.tempSummary(signal) });
  const clear = useMutation({
    mutationFn: () => api.local.clearCache(),
    onSuccess: () => {
      toast.success(t('Temporary files deleted'));
      void qc.invalidateQueries({ queryKey: summaryKey });
      onCleared();
    },
    onError: (error) => toast.error(t('Could not clean the temporary files'), { description: errorMessage(error) })
  });
  const s = summary.data;
  return (
    <div className="mx-3 mt-2 flex flex-wrap items-center gap-2 rounded-2xl border border-border bg-surface-2/40 px-4 py-3 text-sm sm:mx-4">
      {summary.isLoading ? (
        <Skeleton className="h-5 w-64" />
      ) : s ? (
        <>
          <span className="font-semibold tabular-nums text-fg">{t('{size} in {count} files', { size: formatBytes(s.totalBytes), count: s.totalFiles })}</span>
          {s.sections
            .filter((x) => x.files > 0)
            .map((x) => (
              <span key={x.id} className="rounded-full bg-surface-2 px-2.5 py-0.5 text-xs tabular-nums text-fg-muted">
                {sectionLabel(x)} · {formatBytes(x.bytes)}
              </span>
            ))}
        </>
      ) : (
        <span className="text-fg-muted">{errorMessage(summary.error)}</span>
      )}
      <div className="ml-auto flex items-center gap-1">
        <Button variant="ghost" size="sm" icon={<RefreshCw />} onClick={() => void summary.refetch()} loading={summary.isFetching && !summary.isLoading}>
          {t('Refresh')}
        </Button>
        <Button
          variant="secondary"
          size="sm"
          icon={<Eraser />}
          loading={clear.isPending}
          onClick={async () => {
            if (
              await confirm({
                title: t('Empty the playback cache?'),
                description: t('Deletes the files cached for playback and the transcoded audio. They are downloaded again when needed. STRM exports and other files stay.'),
                confirmLabel: t('Empty')
              })
            )
              clear.mutate();
          }}
        >
          {t('Empty the playback cache')}
        </Button>
      </div>
    </div>
  );
}

/**
 * `/temp/*`: the server temporary folder (`local/temp`): the playback cache,
 * the transcoded audio, the STRM exports and the browser uploads in progress.
 * Browse, download, delete, rename and move what is there.
 */
export default function TempFolderPage() {
  const [path, setPath] = useRoutePath('/temp');
  const singleClickFolders = useUi((s) => s.singleClickFolders);
  const describeEntry = useEntryDescriber();
  const qc = useQueryClient();
  // A new key remounts the file manager after the cache is emptied.
  const [generation, setGeneration] = useState(0);
  const provider = useMemo(() => createRootedProvider(createLocalProvider(t('Local files')), TEMP_ROOT, 'local-temp', t('Temporary folder')), []);

  const source: MediaSource = useMemo(
    () => ({
      local: true,
      sourceName: t('Temporary folder'),
      inlineUrl: (e) => dtoOf(e).contentUrl ?? api.local.inlineUrl(e.id),
      downloadUrl: (e) => api.local.downloadUrl(e.id)
    }),
    []
  );
  const actions = useMemo(() => mediaActions(source), [source]);

  return (
    <div className="flex h-full min-h-0 flex-col">
      <PageHeader
        title={t('Temporary folder')}
        description={t('What the server keeps for a while: the playback cache, the transcoded audio, the STRM exports and the uploads in progress.')}
        icon={<FolderClock />}
        className="px-3 pt-3 sm:px-4 [&_p]:hidden sm:[&_p]:block"
      />
      <Summary
        onCleared={() => {
          setGeneration((g) => g + 1);
          void qc.invalidateQueries({ queryKey: ['fm'] });
        }}
      />
      <FileManager
        key={generation}
        singleClickFolders={singleClickFolders}
        provider={provider}
        path={path}
        onPathChange={setPath}
        actions={actions}
        strings={strings}
        locale={fmLocale(getLanguage())}
        rootIcon={<FolderClock />}
        confirmDelete={(entries) => confirmDelete(entries)}
        onError={reportError}
        onSuccess={(operation, entries) => {
          reportSuccess(operation, entries);
          void qc.invalidateQueries({ queryKey: summaryKey });
        }}
        onOpen={(entry, fm) => openMedia(entry, fm.entries, source)}
        describeEntry={describeEntry}
        className="mt-2 flex-1"
      />
    </div>
  );
}

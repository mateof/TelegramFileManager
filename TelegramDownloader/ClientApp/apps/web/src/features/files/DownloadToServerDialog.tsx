import type { DownloadPreviewResult, ExistingFilesAction } from '@tfm/api-client';
import { useQuery } from '@tanstack/react-query';
import { Button, Dialog, DialogContent, RadioGroup, toast } from '@tfm/ui';
import { HardDriveDownload } from 'lucide-react';
import { useState } from 'react';
import { useNavigate } from 'react-router';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { EXISTING_FILES_FEATURE } from '@/lib/serverFeatures';
import { useServerFeature } from '@/lib/useServerFeature';
import { AutoExtractFields } from './archives/AutoExtractFields';
import { autoExtractBody, NO_AUTO_EXTRACT } from './archives/autoExtractOptions';
import { DownloadExistingField } from './ExistingFilesField';
import { FolderBrowser } from './FolderBrowser';
import { createLocalFolder, listLocalFolders, localRel } from './local';

export interface DownloadToServerRequest {
  channelId: string;
  fileIds: string[];
  /** Imported shared collection the files come from. */
  collectionId?: string;
  /** Text of the dialog description (e.g. the file name or "3 items"). */
  label: string;
}

/** "3 of 40 files are already there...", or undefined when none is. */
function existingSummary(preview: DownloadPreviewResult): string | undefined {
  const { files, sameSize, differentSize, partial, downloading } = preview;
  const parts = [
    sameSize > 0 && t('{count} with the same size', { count: sameSize }),
    differentSize > 0 && t('{count} with another size', { count: differentSize }),
    partial > 0 && t('{count} half downloaded', { count: partial }),
    downloading > 0 && t('{count} downloading now', { count: downloading })
  ].filter(Boolean);
  if (parts.length === 0) return undefined;
  return `${t('{count} of {total} files are already in the folder.', { count: sameSize + differentSize + partial + downloading, total: files })} ${parts.join(', ')}.`;
}

/** Pick a local folder and queue `POST /api/v1/transfers/downloads`. */
export function DownloadToServerDialog({ request, onClose }: { request: DownloadToServerRequest | null; onClose(): void }) {
  const navigate = useNavigate();
  const [mode, setMode] = useState<'structure' | 'folder'>('folder');
  const [path, setPath] = useState('/');
  const [busy, setBusy] = useState(false);
  const [autoExtract, setAutoExtract] = useState(NO_AUTO_EXTRACT);
  const [existing, setExisting] = useState<ExistingFilesAction>('overwrite');
  const canChoose = useServerFeature(EXISTING_FILES_FEATURE);
  const target = {
    channelId: request?.channelId ?? '',
    fileIds: request?.fileIds ?? [],
    targetPath: mode === 'structure' ? null : localRel(path),
    sharedCollectionId: request?.collectionId ?? null
  };
  const preview = useQuery({
    queryKey: ['transfers', 'download-preview', target],
    queryFn: ({ signal }) => api.transfers.previewDownload(target, signal),
    enabled: canChoose && !!request,
    staleTime: 0,
    gcTime: 0
  });

  const submit = async () => {
    if (!request) return;
    setBusy(true);
    try {
      const res = await api.transfers.startDownload({
        ...target,
        ...(canChoose ? { existingFiles: existing } : {}),
        ...autoExtractBody(autoExtract)
      });
      toast.success(t('{count} downloads queued', { count: res.accepted }), {
        description: res.skipped.length ? t('{count} could not be resolved', { count: res.skipped.length }) : undefined,
        action: { label: t('Transfers'), onClick: () => navigate('/transfers') }
      });
      setAutoExtract(NO_AUTO_EXTRACT);
      setExisting('overwrite');
      onClose();
    } catch (error) {
      toast.error(t('Could not start the download'), { description: errorMessage(error) });
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open={!!request} onOpenChange={(o) => !o && onClose()}>
      <DialogContent
        size="md"
        title={t('Download to the server')}
        description={request?.label}
        footer={
          <>
            <Button variant="secondary" onClick={onClose}>
              {t('Cancel')}
            </Button>
            <Button icon={<HardDriveDownload />} loading={busy} onClick={() => void submit()}>
              {t('Download')}
            </Button>
          </>
        }
      >
        <div className="flex flex-col gap-4">
          <RadioGroup
            value={mode}
            onValueChange={(v) => setMode(v as 'structure' | 'folder')}
            options={[
              { value: 'folder', label: t('Into a folder of the local files') },
              { value: 'structure', label: t('Keep the folders of the channel') }
            ]}
          />
          {mode === 'folder' && (
            <FolderBrowser
              queryKey={['local']}
              rootName={t('Local files')}
              path={path}
              onPathChange={setPath}
              listFolders={listLocalFolders}
              createFolder={createLocalFolder}
              className="h-72"
            />
          )}
          {mode === 'folder' && (
            <p className="text-xs text-fg-muted">
              {t('Destination')}: <span className="font-medium text-fg">/{localRel(path)}</span>
            </p>
          )}
          {canChoose && (
            <DownloadExistingField
              value={existing}
              onChange={setExisting}
              hint={
                <span aria-live="polite">
                  {preview.data
                    ? existingSummary(preview.data) ?? t('None of the files is in the folder.')
                    : preview.error
                      ? errorMessage(preview.error)
                      : t('Checking the files...')}
                </span>
              }
            />
          )}
          <AutoExtractFields value={autoExtract} onChange={setAutoExtract} />
        </div>
      </DialogContent>
    </Dialog>
  );
}

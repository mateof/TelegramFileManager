import { isApiError, type ApiLibraryFileDto } from '@tfm/api-client';
import { useQuery } from '@tanstack/react-query';
import { Button, Dialog, DialogContent, EmptyState, Spinner } from '@tfm/ui';
import { TriangleAlert } from 'lucide-react';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { libraryKeys } from '../queries';
import { IdentifyDialog } from './IdentifyDialog';

/** A file of a channel as the file manager knows it. */
export interface ChannelFileRef {
  fileId: string;
  fileName: string;
  folderPath: string;
}

/** What the library would say of a file it does not have: nothing known, only its name. */
function unknownFile(channelId: string, file: ChannelFileRef): ApiLibraryFileDto {
  return {
    channelId: Number(channelId),
    fileId: file.fileId,
    fileName: file.fileName,
    folderPath: file.folderPath,
    status: 'absent',
    confidence: 0,
    locked: false,
    parsed: { title: file.fileName.replace(/\.[a-z0-9]{2,4}$/i, ''), year: null, season: null, episode: null, episodeEnd: null, isSeries: false, source: 'file' },
    itemId: null,
    kind: null,
    season: null,
    episode: null,
    item: null
  } as unknown as ApiLibraryFileDto;
}

/** From the file manager: which title of the library a file is in, and how to change it. */
export function IdentifyFileDialog({ channelId, file, onClose }: { channelId: string; file: ChannelFileRef | null; onClose: () => void }) {
  const query = useQuery({
    queryKey: libraryKeys.file(channelId, file?.fileId ?? ''),
    queryFn: async ({ signal }) => {
      try {
        return await api.library.file(channelId, file!.fileId, signal);
      } catch (error) {
        if (isApiError(error) && error.status === 404) return null;
        throw error;
      }
    },
    enabled: !!file,
    // Always as it is now: a scan may have moved it
    gcTime: 0
  });

  if (file && query.data !== undefined && !query.isPlaceholderData) {
    return <IdentifyDialog target={{ type: 'file', file: query.data ?? unknownFile(channelId, file), showCurrent: true }} onClose={onClose} />;
  }
  return (
    <Dialog open={!!file} onOpenChange={(open) => !open && onClose()}>
      <DialogContent size="lg" title={t('Identify file')} description={file?.fileName}>
        {query.isError ? (
          <EmptyState
            icon={<TriangleAlert />}
            title={t('Could not load the library')}
            description={errorMessage(query.error)}
            action={<Button onClick={() => void query.refetch()}>{t('Retry')}</Button>}
          />
        ) : (
          <div className="flex justify-center py-10">
            <Spinner />
          </div>
        )}
      </DialogContent>
    </Dialog>
  );
}

import { useQuery } from '@tanstack/react-query';
import { FileManager } from '@tfm/file-manager';
import { Avatar, EmptyState } from '@tfm/ui';
import { AlertTriangle, FolderTree } from 'lucide-react';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router';
import { DownloadToServerDialog } from '@/features/files/DownloadToServerDialog';
import { confirmDelete, fmLocale, reportError, reportSuccess } from '@/features/files/fileManagerOptions';
import { useEntryDescriber } from '@/features/files/describeEntry';
import { useMe } from '@/auth/useMe';
import { mediaActions, openMedia } from '@/features/files/media';
import { fileManagerStrings } from '@/features/files/strings';
import { useRoutePath } from '@/features/files/useRoutePath';
import { IdentifyDialog } from '@/features/library/components/IdentifyDialog';
import { IdentifyFileDialog } from '@/features/library/components/IdentifyFileDialog';
import { getLanguage, t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { queryKeys } from '@/lib/queryKeys';
import { useChannels } from '@/shell/useChannels';
import { useUi } from '@/stores/ui';
import { ShareDialog, StrmDialog } from '../components/ChannelDialogs';
import { TopicFilter } from '../components/TopicFilter';
import { ChannelHeader, NotIndexed } from '../components/ChannelHeader';
import { channelActions, countLabel, messageIdOf, type ChannelDialog } from '../lib/channelActions';
import { createChannelProvider } from '../lib/channelProvider';

const strings = fileManagerStrings();

/** `/channels/:id/*`: the file manager of a Telegram channel (the splat is the folder path, deep-linkable; `?topic=` one topic of a group with topics). */
export default function ChannelPage() {
  const channelId = useParams()['id'] ?? '';
  const [params, setParams] = useSearchParams();
  const asked = Number(params.get('topic'));
  const topicId = Number.isInteger(asked) && asked > 0 ? asked : undefined;
  const [path, setPath] = useRoutePath(`/channels/${channelId}`, topicId === undefined ? '' : `?topic=${topicId}`);
  const isForum = useChannels().data?.find((c) => String(c.id) === channelId)?.isForum === true;
  const singleClickFolders = useUi((s) => s.singleClickFolders);
  const detail = useQuery({
    queryKey: queryKeys.channel(channelId),
    queryFn: ({ signal }) => api.channels.get(channelId, signal),
    enabled: !!channelId
  });
  const name = detail.data?.name ?? t('Channel');
  const [dialog, setDialog] = useState<ChannelDialog | null>(null);
  // A user only browses and plays: no tools, no Telegram messages
  const isAdmin = useMe().isAdmin;

  useEffect(() => {
    if (detail.data?.name) document.title = `${detail.data.name} · TFM`;
  }, [detail.data?.name]);

  const provider = useMemo(() => createChannelProvider({ channelId, rootName: name, readOnly: !isAdmin, topicId }), [channelId, name, isAdmin, topicId]);
  const describeEntry = useEntryDescriber(channelId);
  const navigate = useNavigate();
  const openMessage = useCallback((messageId: number) => void navigate(`/chat/${encodeURIComponent(channelId)}?message=${messageId}`), [channelId, navigate]);
  const actions = useMemo(
    () => (isAdmin ? channelActions({ channelId, channelName: name, openDialog: setDialog, openMessage }) : mediaActions({ channelId, sourceName: name })),
    [channelId, name, openMessage, isAdmin]
  );

  let body = null;
  if (detail.error) {
    body = <EmptyState icon={<AlertTriangle />} title={t('Could not open the channel')} description={errorMessage(detail.error)} />;
  } else if (detail.data && !detail.data.hasDatabase) {
    body = isAdmin ? <NotIndexed channelId={channelId} name={name} /> : <EmptyState icon={<FolderTree />} title={t('This channel has no files yet')} />;
  } else if (detail.data) {
    body = (
      <FileManager
        singleClickFolders={singleClickFolders}
        key={channelId}
        provider={provider}
        path={path}
        onPathChange={setPath}
        actions={actions}
        strings={strings}
        locale={fmLocale(getLanguage())}
        rootIcon={<FolderTree />}
        header={
          (isForum || topicId !== undefined) && (
            <TopicFilter channelId={channelId} value={topicId} onChange={(id) => setParams(id === undefined ? {} : { topic: String(id) }, { replace: true })} />
          )
        }
        confirmDelete={(entries) =>
          confirmDelete(
            entries,
            [
              // The filter hides part of a folder, but deleting it takes everything inside
              topicId !== undefined && entries.some((e) => e.kind === 'folder') && t('Folders are deleted whole, with the files of the other topics too.'),
              t('The Telegram messages are deleted too.')
            ]
              .filter(Boolean)
              .join(' ')
          )
        }
        onError={reportError}
        onSuccess={reportSuccess}
        onOpen={(entry, fm) =>
          openMedia(entry, fm.entries, {
            channelId,
            sourceName: name,
            goTo: (e) => {
              if (!isAdmin) return undefined;
              const messageId = messageIdOf(e);
              return messageId === null ? undefined : { label: t('Go to the message'), run: () => openMessage(messageId) };
            }
          })
        }
        describeEntry={describeEntry}
        className="flex-1"
      />
    );
  }

  return (
    <div className="flex h-full min-h-0 flex-col">
      {isAdmin ? (
        <ChannelHeader channelId={channelId} detail={detail.data} loading={detail.isLoading} />
      ) : (
        <div className="flex shrink-0 items-center gap-3 border-b border-border px-3 py-2.5 sm:px-4">
          <Avatar src={api.channels.imageUrl(channelId)} name={name} square />
          <h1 className="min-w-0 flex-1 truncate text-base font-semibold tracking-tight text-fg sm:text-lg">{name}</h1>
        </div>
      )}
      {body}
      <DownloadToServerDialog
        request={dialog?.type === 'download' ? { channelId, fileIds: dialog.entries.map((e) => e.id), label: countLabel(dialog.entries) } : null}
        onClose={() => setDialog(null)}
      />
      <StrmDialog channelId={channelId} request={dialog?.type === 'strm' ? dialog : null} onClose={() => setDialog(null)} />
      <IdentifyDialog
        target={dialog?.type === 'series' ? { type: 'folder', channelId, path: dialog.path, name: dialog.name } : null}
        onClose={() => setDialog(null)}
      />
      <IdentifyFileDialog channelId={channelId} file={dialog?.type === 'library' ? dialog.file : null} onClose={() => setDialog(null)} />
      <ShareDialog channelId={channelId} request={dialog?.type === 'share' ? dialog : null} onClose={() => setDialog(null)} />
    </div>
  );
}

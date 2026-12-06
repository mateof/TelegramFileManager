import type { ApiArchiveOperationDto, ArchiveErrorCode } from '@tfm/api-client';
import { t } from '@/i18n';
import { formatBytes } from '@/lib/format';

const baseName = (path: string | null | undefined) => (path ?? '').replace(/\/+$/, '').split('/').pop() || (path ?? '');

/** "Extracting Album.rar", "Album.rar extracted", "Fotos.zip created"... */
export function archiveTitle(dto: ApiArchiveOperationDto): string {
  if (dto.kind === 'extract') {
    const name = baseName(dto.source);
    if (dto.phase === 'done') return t('{name} extracted', { name });
    if (dto.phase === 'failed') return t('Could not extract {name}', { name });
    if (dto.phase === 'cancelled') return t('Extraction of {name} cancelled', { name });
    return t('Extracting {name}', { name });
  }
  const name = baseName(dto.destination) || baseName(dto.source);
  if (dto.phase === 'done') return t('{name} created', { name });
  if (dto.phase === 'failed') return t('Could not create {name}', { name });
  if (dto.phase === 'cancelled') return t('Compression of {name} cancelled', { name });
  return t('Creating {name}', { name });
}

/** Second line while it runs. */
export function archivePhaseText(dto: ApiArchiveOperationDto): string {
  switch (dto.phase) {
    case 'queued':
      return t('Waiting for the operation in progress');
    case 'preparing':
      return t('Preparing...');
    default:
      if (dto.totalBytes > 0)
        return t('{done} of {total}', { done: formatBytes(dto.processedBytes), total: formatBytes(dto.totalBytes) });
      return dto.processedFiles > 0 ? t('{count} files', { count: dto.processedFiles }) : t('Working...');
  }
}

/** Where the result is, once finished. */
export function archiveResultText(dto: ApiArchiveOperationDto): string | undefined {
  if (dto.phase !== 'done' || !dto.destination) return undefined;
  const where = `/${dto.destination}`;
  if (dto.kind === 'compress') return where;
  return dto.archivesDeleted ? t('In {path} (archive deleted)', { path: where }) : t('In {path}', { path: where });
}

/** The reason of a failed operation, translated from its code. */
export function archiveErrorText(code: ArchiveErrorCode | null | undefined, fallback?: string | null): string {
  switch (code) {
    case 'password_required':
      return t('The archive is protected with a password.');
    case 'wrong_password':
      return t('The password is not correct.');
    case 'not_enough_space':
      return t('There is not enough free space on the server disk.');
    case 'missing_volume':
      return t('A part of the archive is missing: put every volume in the same folder.');
    case 'unsupported':
      return t('This archive format is not supported.');
    case 'corrupt':
      return t('The archive is damaged or incomplete.');
    case 'not_found':
      return t('The file or folder no longer exists.');
    case 'tool_missing':
      return t('7-Zip is not installed on the server.');
    default:
      return fallback || t('The operation failed.');
  }
}

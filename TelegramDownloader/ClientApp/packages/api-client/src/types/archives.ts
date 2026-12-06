/** Archives of the local files (capability `local.archives`). Mirrors `Models/Api/ArchiveDtos.cs`. */

export type ArchiveOperationKind = 'extract' | 'compress';
export type ArchiveOperationPhase = 'queued' | 'preparing' | 'working' | 'done' | 'failed' | 'cancelled';
export type ArchiveErrorCode =
  | 'password_required'
  | 'wrong_password'
  | 'not_enough_space'
  | 'missing_volume'
  | 'unsupported'
  | 'corrupt'
  | 'not_found'
  | 'tool_missing';
export type ArchiveFormat = 'zip' | '7z' | 'tar.gz';
export type ArchiveLevel = 'fastest' | 'normal' | 'maximum';
export type ArchiveOverwrite = 'rename' | 'skip' | 'overwrite';

/** GET /api/v1/local/archives/info */
export interface ApiArchiveInfoDto {
  extractFormats: string[];
  /** `zip`, `tar.gz`, and `7z` when 7-Zip is installed. */
  createFormats: ArchiveFormat[];
  sevenZipAvailable: boolean;
  levels: ArchiveLevel[];
}

/** Body of POST /api/v1/local/archives/entries */
export interface ArchiveEntriesRequest {
  /** Archive (any volume of a set), relative to the local root. */
  path: string;
  password?: string | null;
  maxEntries?: number;
}

export interface ApiArchiveEntryDto {
  path: string;
  isDirectory: boolean;
  size: number;
  compressedSize: number;
  modified?: string | null;
  isEncrypted: boolean;
}

export interface ApiArchiveListingDto {
  format: string;
  volumeCount: number;
  isEncrypted: boolean;
  isSolid: boolean;
  fileCount: number;
  folderCount: number;
  /** Size once extracted. */
  totalSize: number;
  entries: ApiArchiveEntryDto[];
  truncated: boolean;
}

/** Body of POST /api/v1/local/archives/extract */
export interface ExtractArchiveRequest {
  path: string;
  /** Folder to extract into (relative to the local root); default the folder of the archive. */
  destination?: string | null;
  /** Into a new folder named after the archive (default true). */
  intoFolder?: boolean;
  overwrite?: ArchiveOverwrite;
  password?: string | null;
  /** Delete every volume after a complete extraction. */
  deleteArchive?: boolean;
}

/** Body of POST /api/v1/local/archives/compress */
export interface CompressRequest {
  /** Items of one folder, relative to the local root. */
  paths: string[];
  destination?: string | null;
  /** Without extension; default the item's or the folder's name. */
  name?: string | null;
  format?: ArchiveFormat;
  level?: ArchiveLevel;
}

export interface ArchiveOperationStartedDto {
  operationId: string;
}

export interface ApiArchiveFailureDto {
  path: string;
  reason: string;
}

/** GET /api/v1/archive-operations/{id} and the `ArchiveProgress` message of /hubs/events. */
export interface ApiArchiveOperationDto {
  id: string;
  kind: ArchiveOperationKind;
  /** Archive (extract) or selection (compress), relative to the local root. */
  source: string;
  /** Folder extracted into / archive created, relative to the local root. */
  destination?: string | null;
  /** Started by "extract when the download finishes". */
  automatic: boolean;
  phase: ArchiveOperationPhase;
  totalFiles: number;
  totalBytes: number;
  processedFiles: number;
  processedBytes: number;
  /** 0-100. */
  progress: number;
  currentItem?: string | null;
  failedCount: number;
  failed: ApiArchiveFailureDto[];
  archivesDeleted: boolean;
  cancelRequested: boolean;
  error?: string | null;
  errorCode?: ArchiveErrorCode | null;
  startedAt: string;
  finishedAt?: string | null;
}

export function isFinalArchivePhase(phase: ArchiveOperationPhase): boolean {
  return phase === 'done' || phase === 'failed' || phase === 'cancelled';
}

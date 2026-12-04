import type { HttpClient } from '../http';
import type {
  ApiArchiveInfoDto,
  ApiArchiveListingDto,
  ApiArchiveOperationDto,
  ArchiveEntriesRequest,
  ArchiveOperationStartedDto,
  CompressRequest,
  ExtractArchiveRequest
} from '../types/archives';

const LOCAL = '/api/v1/local/archives';
const OPS = '/api/v1/archive-operations';
const enc = encodeURIComponent;

/**
 * Archives of the local files (capability `local.archives`): list, extract
 * and compress. Extractions and compressions run in the background one at
 * a time; follow them with {@link get} or the `ArchiveProgress` message of
 * /hubs/events.
 */
export function createArchivesApi(http: HttpClient) {
  return {
    /** GET /api/v1/local/archives/info: formats this server extracts and creates. */
    info: (signal?: AbortSignal) => http.get<ApiArchiveInfoDto>(`${LOCAL}/info`, { signal }),
    /** POST /api/v1/local/archives/entries: what an archive contains (400 `password_required`...). */
    entries: (body: ArchiveEntriesRequest, signal?: AbortSignal) => http.post<ApiArchiveListingDto>(`${LOCAL}/entries`, body, { signal }),
    /** POST /api/v1/local/archives/extract (202) */
    extract: (body: ExtractArchiveRequest) => http.post<ArchiveOperationStartedDto>(`${LOCAL}/extract`, body),
    /** POST /api/v1/local/archives/compress (202) */
    compress: (body: CompressRequest) => http.post<ArchiveOperationStartedDto>(`${LOCAL}/compress`, body),
    /** GET /api/v1/archive-operations: queued and running first, then those finished in the last 30 minutes. */
    list: (signal?: AbortSignal) => http.get<ApiArchiveOperationDto[]>(OPS, { signal }),
    /** GET /api/v1/archive-operations/{id} */
    get: (id: string, signal?: AbortSignal) => http.get<ApiArchiveOperationDto>(`${OPS}/${enc(id)}`, { signal }),
    /** POST /api/v1/archive-operations/{id}/cancel (202; 409 when it already finished) */
    cancel: (id: string) => http.post<ApiArchiveOperationDto | null>(`${OPS}/${enc(id)}/cancel`)
  };
}

export type ArchivesApi = ReturnType<typeof createArchivesApi>;

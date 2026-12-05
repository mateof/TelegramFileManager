import type { HttpClient, Paged } from '../http';
import type {
  ApiAudiobookBookmarkDto,
  ApiAudiobookDetailDto,
  ApiAudiobookDto,
  ApiAudiobookGroupDto,
  ApiAudiobookProgressDto,
  ApiAudiobookScanStateDto,
  ApiBookCandidateDto,
  ApiBookProviderDto,
  AudiobookProgressRequest,
  AudiobookSearchQuery,
  AudiobooksQuery
} from '../types/audiobooks';

const BASE = '/api/v1/audiobooks';
const enc = encodeURIComponent;

/**
 * Audiobooks found in the channel indexes, their chapters, listening progress and bookmarks.
 * The catalogue answers 503 `audiobooks_disabled` while they are switched off.
 */
export function createAudiobooksApi(http: HttpClient) {
  return {
    /** GET /api/v1/audiobooks (paged) */
    list: (query: AudiobooksQuery = {}, signal?: AbortSignal): Promise<Paged<ApiAudiobookDto>> =>
      http.getPaged<ApiAudiobookDto>(BASE, { query: { ...query }, signal }),
    /** GET /api/v1/audiobooks/continue */
    continue: (limit = 20, signal?: AbortSignal) => http.get<ApiAudiobookDto[]>(`${BASE}/continue`, { query: { limit }, signal }),
    /** GET /api/v1/audiobooks/recent */
    recent: (limit = 30, signal?: AbortSignal) => http.get<ApiAudiobookDto[]>(`${BASE}/recent`, { query: { limit }, signal }),
    /** GET /api/v1/audiobooks/authors */
    authors: (signal?: AbortSignal) => http.get<ApiAudiobookGroupDto[]>(`${BASE}/authors`, { signal }),
    /** GET /api/v1/audiobooks/series */
    series: (signal?: AbortSignal) => http.get<ApiAudiobookGroupDto[]>(`${BASE}/series`, { signal }),
    /** GET /api/v1/audiobooks/{id} */
    get: (id: string, signal?: AbortSignal) => http.get<ApiAudiobookDetailDto>(`${BASE}/${enc(id)}`, { signal }),

    /** POST /api/v1/audiobooks/scan (202; 409 `already_running`) */
    scan: (body: { channelId?: string; force?: boolean } = {}) => http.post<void>(`${BASE}/scan`, body),
    /** GET /api/v1/audiobooks/scan: null before the first scan. */
    scanState: (signal?: AbortSignal) => http.get<ApiAudiobookScanStateDto | null>(`${BASE}/scan`, { signal }),
    /** DELETE /api/v1/audiobooks/scan */
    cancelScan: () => http.delete<void>(`${BASE}/scan`),

    /** GET /api/v1/audiobooks/providers */
    providers: (signal?: AbortSignal) => http.get<ApiBookProviderDto[]>(`${BASE}/providers`, { signal }),
    /** GET /api/v1/audiobooks/providers/search: scored against the book names when `bookId` is given. */
    search: (query: AudiobookSearchQuery, signal?: AbortSignal) =>
      http.get<ApiBookCandidateDto[]>(`${BASE}/providers/search`, { query: { ...query }, signal }),
    /** PUT /api/v1/audiobooks/{id}/identify */
    identify: (id: string, provider: string, providerId: string) =>
      http.put<ApiAudiobookDetailDto>(`${BASE}/${enc(id)}/identify`, { provider, providerId }),
    /** DELETE /api/v1/audiobooks/{id}/identify */
    unidentify: (id: string) => http.delete<ApiAudiobookDetailDto>(`${BASE}/${enc(id)}/identify`),
    /** POST /api/v1/audiobooks/{id}/ignore */
    ignore: (id: string) => http.post<ApiAudiobookDetailDto>(`${BASE}/${enc(id)}/ignore`),
    /** DELETE /api/v1/audiobooks/{id}/ignore */
    unignore: (id: string) => http.delete<ApiAudiobookDetailDto>(`${BASE}/${enc(id)}/ignore`),
    /** POST /api/v1/audiobooks/{id}/refresh: reads the files and the metadata again. */
    refresh: (id: string) => http.post<ApiAudiobookDetailDto>(`${BASE}/${enc(id)}/refresh`),

    /** PUT /api/v1/audiobooks/{id}/progress */
    setProgress: (id: string, body: AudiobookProgressRequest) => http.put<ApiAudiobookProgressDto>(`${BASE}/${enc(id)}/progress`, body),
    /** URL of the progress endpoint, for `fetch(..., { keepalive: true })` when the page goes away. */
    progressUrl: (id: string) => http.url(`${BASE}/${enc(id)}/progress`),
    /** DELETE /api/v1/audiobooks/{id}/progress: back to the start. */
    resetProgress: (id: string) => http.delete<void>(`${BASE}/${enc(id)}/progress`),
    /** POST /api/v1/audiobooks/{id}/finished */
    markFinished: (id: string) => http.post<ApiAudiobookProgressDto>(`${BASE}/${enc(id)}/finished`),
    /** DELETE /api/v1/audiobooks/{id}/finished */
    markNotFinished: (id: string) => http.delete<ApiAudiobookProgressDto>(`${BASE}/${enc(id)}/finished`),

    /** POST /api/v1/audiobooks/{id}/bookmarks */
    addBookmark: (id: string, positionMs: number, note?: string | null) =>
      http.post<ApiAudiobookBookmarkDto>(`${BASE}/${enc(id)}/bookmarks`, { positionMs, note: note ?? null }),
    /** PATCH /api/v1/audiobooks/{id}/bookmarks/{bookmarkId} */
    updateBookmark: (id: string, bookmarkId: string, note: string | null) =>
      http.patch<ApiAudiobookBookmarkDto>(`${BASE}/${enc(id)}/bookmarks/${enc(bookmarkId)}`, { note }),
    /** DELETE /api/v1/audiobooks/{id}/bookmarks/{bookmarkId} */
    deleteBookmark: (id: string, bookmarkId: string) => http.delete<void>(`${BASE}/${enc(id)}/bookmarks/${enc(bookmarkId)}`)
  };
}

export type AudiobooksApi = ReturnType<typeof createAudiobooksApi>;

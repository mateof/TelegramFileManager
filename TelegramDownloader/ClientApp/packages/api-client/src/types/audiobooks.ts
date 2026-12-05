// Audiobooks: /api/v1/audiobooks (mirrors Models/Api/AudiobookDtos.cs)
import type { PagedQuery } from '../http';

/** Identification status of a book (same values as the library files). */
export type AudiobookStatus = 'matched' | 'review' | 'unmatched' | 'ignored';

/** Where the chapters come from: the files, one per file, the Audible edition, or none. */
export type AudiobookChapterSource = 'embedded' | 'files' | 'audnexus' | 'none';

export interface AudiobookSeriesRef {
  name: string;
  /** As the provider writes it: "2", "2.5". */
  sequence: string | null;
}

/** Listening progress on the book timeline (every track one after the other). */
export interface ApiAudiobookProgressDto {
  positionMs: number;
  durationMs: number;
  /** 0-1 */
  progress: number;
  finished: boolean;
  finishedAt: string | null;
  speed: number | null;
  startedAt: string;
  lastPlayedAt: string;
}

export interface ApiAudiobookDto {
  id: string;
  title: string;
  subtitle: string | null;
  authors: string[];
  narrators: string[];
  series: AudiobookSeriesRef[];
  year: number | null;
  language: string | null;
  coverUrl: string | null;
  durationMs: number;
  size: number;
  trackCount: number;
  chapterCount: number;
  status: AudiobookStatus | (string & {});
  confidence: number;
  locked: boolean;
  provider: string | null;
  channelId: number;
  folderPath: string;
  createdAt: string;
  progress: ApiAudiobookProgressDto | null;
}

export interface ApiAudiobookTrackDto {
  index: number;
  fileId: string;
  fileName: string;
  title: string | null;
  size: number;
  durationMs: number;
  /** Where the track starts on the book timeline. */
  startMs: number;
  isSplit: boolean;
  messageId: number | null;
  contentUrl: string;
  /** What to play (a transcoded copy for formats browsers do not play). */
  playbackUrl: string;
}

export interface ApiAudiobookChapterDto {
  index: number;
  title: string;
  startMs: number;
  endMs: number;
}

export interface ApiAudiobookBookmarkDto {
  id: string;
  positionMs: number;
  note: string | null;
  createdAt: string;
}

export interface ApiAudiobookParsedDto {
  title: string;
  author: string | null;
  narrator: string | null;
  series: string | null;
  sequence: string | null;
  year: number | null;
}

export interface ApiAudiobookDetailDto extends ApiAudiobookDto {
  description: string | null;
  publisher: string | null;
  genres: string[];
  rating: number | null;
  providerId: string | null;
  externalIds: Record<string, string>;
  matchSource: 'auto' | 'manual' | (string & {});
  chapterSource: AudiobookChapterSource | (string & {});
  error: string | null;
  parsed: ApiAudiobookParsedDto;
  tracks: ApiAudiobookTrackDto[];
  chapters: ApiAudiobookChapterDto[];
  bookmarks: ApiAudiobookBookmarkDto[];
}

/** An author or a series. */
export interface ApiAudiobookGroupDto {
  name: string;
  count: number;
  coverUrl: string | null;
  /** Series: in reading order. */
  bookIds: string[];
}

export interface ApiBookCandidateDto {
  provider: string;
  providerName: string;
  providerId: string;
  title: string;
  subtitle: string | null;
  authors: string[];
  narrators: string[];
  series: AudiobookSeriesRef[];
  year: number | null;
  language: string | null;
  coverUrl: string | null;
  durationMs: number | null;
  link: string | null;
  score: number | null;
}

export interface ApiAudiobookScanStateDto {
  running: boolean;
  cancelled: boolean;
  startedAt: string | null;
  finishedAt: string | null;
  scope: string;
  force: boolean;
  channelsTotal: number;
  channelsScanned: number;
  currentChannel: string | null;
  booksFound: number;
  booksToProcess: number;
  booksProcessed: number;
  booksNew: number;
  booksRemoved: number;
  matched: number;
  review: number;
  unmatched: number;
  failed: number;
  error: string | null;
}

export interface ApiBookProviderDto {
  id: string;
  name: string;
  website: string;
  keyUrl: string;
  requiresKey: boolean;
  enabled: boolean;
  priority: number;
  apiKey: string | null;
  apiKeySet: boolean;
}

export interface AudiobooksQuery extends PagedQuery {
  search?: string;
  author?: string;
  series?: string;
  narrator?: string;
  /** Default: every book but the ignored ones. */
  status?: 'identified' | AudiobookStatus | 'all';
  progress?: 'inProgress' | 'finished' | 'notStarted';
  includeHidden?: boolean;
}

export interface AudiobookProgressRequest {
  positionMs: number;
  durationMs?: number | null;
  /** Omit to let the server decide (finished within the last 30 s). */
  finished?: boolean | null;
  speed?: number | null;
}

export interface AudiobookSearchQuery {
  q?: string;
  author?: string;
  provider?: string;
  bookId?: string;
}

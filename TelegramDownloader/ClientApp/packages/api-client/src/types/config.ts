// Application configuration: /api/v1/config (mirrors the config classes of Models/Api/SystemDtos.cs
// and Models.LibraryFolderRule)
import type { ApiBookProviderDto } from './audiobooks';
import type { ApiLibraryProviderDto, LibraryProviderConfigDto } from './library';

/** `StreamingMode` names accepted/returned in `strmStreamingMode` (the server sends `ToString()` of the enum). */
export const StrmStreamingMode = {
  DirectStream: 'DirectStream',
  ProgressiveCache: 'ProgressiveCache',
  Preload: 'Preload'
} as const;

export type StrmStreamingMode = (typeof StrmStreamingMode)[keyof typeof StrmStreamingMode];

/** What a channel folder holds for the media library: `movie`, `series`, `audiobook` or `ignore`. */
/** `documentary`: server feature `library.documentaries`. */
export type LibraryFolderRuleKind = 'movie' | 'series' | 'documentary' | 'audiobook' | 'ignore';

/** The topics of a group with topics the library scans (mirrors `Models.LibraryChannelTopics`). */
export interface LibraryChannelTopics {
  channelId: number;
  /** Topic ids (1: "General"). A group not listed is scanned whole. */
  topics: number[];
}

/** A folder of a channel index and the kind of content the library should expect there (mirrors `Models.LibraryFolderRule`). */
export interface LibraryFolderRule {
  channelId: number;
  /** Folder path as stored in the index (`/Series/`); `/` is the whole channel. */
  path: string;
  /**
   * In a group with topics, the topic the rule is for (1: "General"): it
   * decides every file of the topic and wins over the folder rules. Its
   * `path` is `/`.
   */
  topicId?: number | null;
  /** `movie`, `series` or `ignore`. */
  kind: LibraryFolderRuleKind | (string & {});
  /**
   * Series only: the title every file of the folder belongs to. On an update,
   * `providerId` null or missing keeps the one the rule has and `''` clears it.
   */
  provider?: string | null;
  providerId?: string | null;
  title?: string | null;
  year?: number | null;
}

/** Built-in name cleanup rules of the library, in the order the server applies them. */
export type LibraryCleanupPreset =
  | 'websites'
  | 'channel-prefix'
  | 'mentions'
  | 'leading-number'
  | 'cut-parenthesis'
  | 'cut-bracket'
  | 'cut-dash'
  | 'glued-quality'
  | 'parentheses'
  | 'brackets';

/** A regular expression the library applies to names before looking for the title (mirrors `Models.LibraryCleanupRule`). */
export interface LibraryCleanupRule {
  pattern: string;
  /** `remove` replaces what matches; `cut` drops it and everything after it, keeping the year and the episode. */
  mode: 'remove' | 'cut';
  /** What `remove` puts instead of the match; empty deletes it. */
  replacement?: string | null;
  enabled: boolean;
}

/** Application configuration exposed for reading and updating. */
export interface AppConfigDto {
  shouldNotify: boolean;
  timeSleepBetweenTransactions: number;
  splitSize: number;
  maxSimultaneousDownloads: number;
  checkHash: boolean;
  maxImageUploadSizeInMb: number;
  maxPreloadFileSizeInMb: number;
  shouldShowCaptionPath: boolean;
  shouldShowLogInTerminal: boolean;
  /** `DirectStream`, `ProgressiveCache` or `Preload`. */
  strmStreamingMode: StrmStreamingMode | (string & {});
  shouldShowPaginatedFileChannel: boolean;
  showChannelImages: boolean;
  showHiddenChannels: boolean;
  favouriteChannels: number[];
  hiddenChannels: number[];
  enableTaskPersistence: boolean;
  taskPersistenceDebounceSeconds: number;
  staleTaskCleanupDays: number;
  autoResumeOnStartup: boolean;
  enableVideoTranscoding: boolean;
  enableRefreshOwnChannels: boolean;
  /** Index refreshes search one media type after another instead of all at once. */
  refreshOneTypeAtATime: boolean;
  enableMemorySplitUpload: boolean;
  memorySplitSizeGB: number;
  parallelTransfers: number;
  enableMultiConnectionDownloads: boolean;
  downloadConnections: number;
  multiConnectionPartSizeKB: number;
  multiConnectionBlockSizeMB: number;
  multiConnectionMinFileSizeMB: number;
  enableMultiConnectionUploads: boolean;
  uploadConnections: number;
  /** Keep a disk copy of the audio and video played; off: streamed through memory only. Absent on older servers. */
  playbackDiskCache?: boolean;
  /** How the web player gets audio and video: disk cache, straight from Telegram, or a memory buffer ahead of the player. Absent on older servers. */
  playbackMode?: PlaybackMode;
  /** Audio: `same` (like the video) or its own mode. Absent on older servers. */
  audioPlaybackMode?: AudioPlaybackMode;
  /** Seconds of media the memory buffer keeps ahead of the player (10-900). */
  playbackBufferSeconds?: number;
  /** Once full, a buffer downloads again when less than this percentage of it is left (10-100). */
  playbackBufferRefillPercent?: number;
  /** MB all the memory buffers may use together (16-4096). */
  playbackBufferMaxMB?: number;
  /** Always use the touch file manager in the web UI, also on desktop. */
  useMobileFileManagerAlways: boolean;
  /** Virtual scrolling in the web UI file manager. */
  hasFileManagerVirtualScroll: boolean;
  /** API key for apps, masked (`****` + the last 4 characters); null when none is set here. */
  mobileApiKey: string | null;
  /** An API key is configured (here or in config.json). */
  mobileApiKeySet: boolean;
  /** WebDAV user name. */
  webDavUser: string | null;
  /** A WebDAV password is configured (the password itself is never returned). */
  webDavPasswordSet: boolean;
  libraryEnabled: boolean;
  libraryLanguage: string;
  libraryAutoScan: boolean;
  /** Channels to scan; empty means every indexed channel. */
  libraryIncludedChannels: number[];
  libraryExcludedChannels: number[];
  /** Groups with topics of which only some topics are scanned. Missing on older servers. */
  libraryChannelTopics?: LibraryChannelTopics[];
  libraryWatchedThreshold: number;
  /** Metadata providers with masked keys. Update them with `libraryProviders` in the PATCH body. */
  libraryProviders: ApiLibraryProviderDto[];
  /** What each channel folder holds: `movie`, `series`, `audiobook` or `ignore`. Longest path wins. */
  libraryFolderRules: LibraryFolderRule[];
  /** Built-in name cleanup rules turned on. */
  libraryCleanupPresets: (LibraryCleanupPreset | (string & {}))[];
  /** The user's own name cleanup rules, applied in order after the built-in ones. */
  libraryCleanupRules: LibraryCleanupRule[];
  audiobooksEnabled?: boolean;
  audiobookAutoScan?: boolean;
  /** ISO 639-1 language of the books looked for (`es`). */
  audiobookLanguage?: string;
  /** Audible store: es, us, uk, de, fr, it, ca, au, jp, in. */
  audibleRegion?: string;
  /** Book providers (keys masked), in priority order. Update them with `audiobookProviders` in the PATCH body. */
  audiobookProviders?: ApiBookProviderDto[];
}

/**
 * Partial configuration update. Only the properties present in the request body are applied;
 * everything else keeps its current value.
 */
export interface UpdateConfigRequest {
  shouldNotify?: boolean | null;
  timeSleepBetweenTransactions?: number | null;
  splitSize?: number | null;
  maxSimultaneousDownloads?: number | null;
  checkHash?: boolean | null;
  maxImageUploadSizeInMb?: number | null;
  maxPreloadFileSizeInMb?: number | null;
  shouldShowCaptionPath?: boolean | null;
  shouldShowLogInTerminal?: boolean | null;
  strmStreamingMode?: StrmStreamingMode | (string & {}) | null;
  shouldShowPaginatedFileChannel?: boolean | null;
  showChannelImages?: boolean | null;
  showHiddenChannels?: boolean | null;
  enableTaskPersistence?: boolean | null;
  taskPersistenceDebounceSeconds?: number | null;
  staleTaskCleanupDays?: number | null;
  autoResumeOnStartup?: boolean | null;
  enableVideoTranscoding?: boolean | null;
  enableRefreshOwnChannels?: boolean | null;
  refreshOneTypeAtATime?: boolean | null;
  enableMemorySplitUpload?: boolean | null;
  memorySplitSizeGB?: number | null;
  parallelTransfers?: number | null;
  enableMultiConnectionDownloads?: boolean | null;
  downloadConnections?: number | null;
  multiConnectionPartSizeKB?: number | null;
  multiConnectionBlockSizeMB?: number | null;
  multiConnectionMinFileSizeMB?: number | null;
  enableMultiConnectionUploads?: boolean | null;
  uploadConnections?: number | null;
  playbackDiskCache?: boolean | null;
  playbackMode?: PlaybackMode | null;
  audioPlaybackMode?: AudioPlaybackMode | null;
  playbackBufferSeconds?: number | null;
  playbackBufferRefillPercent?: number | null;
  playbackBufferMaxMB?: number | null;
  useMobileFileManagerAlways?: boolean | null;
  hasFileManagerVirtualScroll?: boolean | null;
  /** New API key for apps (8+ characters). Omit to keep, `""` to remove (config.json applies). */
  mobileApiKey?: string | null;
  /** WebDAV user. Omit to keep, `""` to clear. */
  webDavUser?: string | null;
  /** WebDAV password (write-only). Omit to keep, `""` to clear. */
  webDavPassword?: string | null;
  libraryEnabled?: boolean | null;
  libraryLanguage?: string | null;
  libraryAutoScan?: boolean | null;
  libraryIncludedChannels?: number[] | null;
  libraryExcludedChannels?: number[] | null;
  /** Replaces the whole list of topic selections. */
  libraryChannelTopics?: LibraryChannelTopics[] | null;
  libraryWatchedThreshold?: number | null;
  /** Per provider: `enabled`, `apiKey` (omit to keep, empty to clear) and `priority`. */
  libraryProviders?: LibraryProviderConfigDto[] | null;
  /** Replaces the whole list of folder rules (`channelId`, `path`, `kind`). */
  libraryFolderRules?: LibraryFolderRule[] | null;
  /** Replaces the built-in name cleanup rules turned on. */
  libraryCleanupPresets?: string[] | null;
  /** Replaces the user's own name cleanup rules. An invalid regular expression answers 400. */
  libraryCleanupRules?: LibraryCleanupRule[] | null;
  audiobooksEnabled?: boolean | null;
  audiobookAutoScan?: boolean | null;
  audiobookLanguage?: string | null;
  audibleRegion?: string | null;
  /** Per book provider (`itunes`, `google`, `openlibrary`, `audible`): `enabled`, `apiKey`, `priority`. */
  audiobookProviders?: LibraryProviderConfigDto[] | null;
}

/** `disk`: copy in the disk cache · `direct`: straight from Telegram · `buffer`: memory buffer ahead of the player, freed as it plays. */
export type PlaybackMode = 'disk' | 'direct' | 'buffer';

/** Audio playback: `same` plays it like the video. */
export type AudioPlaybackMode = 'same' | PlaybackMode;

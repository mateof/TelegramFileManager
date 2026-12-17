# Reference

The authoritative, always-current reference is the OpenAPI document the running
server serves at **`/swagger/api-v1/swagger.json`** (browsable at
**`/api-docs`**). This page is a hand-maintained companion.

## Conventions recap

- Base path: `/api/v1`. Real-time hub: `/hubs/transfers`.
- Every request carries the API key (`X-Api-Key` header, or `apiKey` /
  `access_token` query). See [getting-started.md](getting-started.md).
- Every response is the envelope `{ success, data, error, message, page }`.
- **Sess.** in the table below marks endpoints that also require a signed-in
  Telegram account (`401 not_logged_in` otherwise).

## Endpoint index

### Auth

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/auth/status` | | Current authentication state. |
| GET | `/api/v1/auth/me` | | Signed-in Telegram user (`401` if none). |
| POST | `/api/v1/auth/login` | | Advance the phone login one step. |
| POST | `/api/v1/auth/qr` | | Start a QR login session. |
| GET | `/api/v1/auth/qr/{sessionId}` | | Poll a QR session. |
| POST | `/api/v1/auth/qr/{sessionId}/password` | | Supply the 2FA password to a QR session. |
| DELETE | `/api/v1/auth/qr/{sessionId}` | | Cancel a QR session. |
| POST | `/api/v1/auth/logout` | | Sign out. |

### Channels

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/channels` | ✓ | List chats (`onlySaved`, `favoritesOnly`, `hiddenOnly`, `includeHidden`, `search`, sort, paging). |
| GET | `/api/v1/channels/folders` | ✓ | Chats grouped by Telegram folder. |
| GET | `/api/v1/channels/favorites` | ✓ | Favourite channels. |
| POST | `/api/v1/channels/{id}/favorite` | ✓ | Add favourite. |
| DELETE | `/api/v1/channels/{id}/favorite` | ✓ | Remove favourite. |
| GET | `/api/v1/channels/hidden` | ✓ | Hidden channels. |
| POST | `/api/v1/channels/{id}/hidden` | ✓ | Hide channel. |
| DELETE | `/api/v1/channels/{id}/hidden` | ✓ | Unhide channel. |
| GET | `/api/v1/channels/{id}` | ✓ | Details + indexed-content stats. |
| POST | `/api/v1/channels` | ✓ | Create a channel. |
| POST | `/api/v1/channels/{id}/database` | ✓ | Create the local index. |
| DELETE | `/api/v1/channels/{id}/database` | ✓ | Drop the local index. |
| POST | `/api/v1/channels/{id}/leave` | ✓ | Leave / delete a channel. |
| POST | `/api/v1/channels/{id}/refresh` | ✓ | Index new files (background). |
| GET | `/api/v1/channels/{id}/refresh` | ✓ | Is a refresh running? |
| GET | `/api/v1/channels/{id}/refresh/result` | ✓ | What the last refresh added, per type. |
| GET | `/api/v1/channels/{id}/refresh/progress` | ✓ | Live progress of the running refresh (`null` if none). |
| DELETE | `/api/v1/channels/{id}/refresh` | ✓ | Cancel the running refresh (202, or 404 if none). |
| GET | `/api/v1/channels/{id}/messages` | ✓ | Recent message history. |
| GET | `/api/v1/channels/{id}/messages/window` | ✓ | History before, after or around a message (`before`, `after`, `around`, `limit`). |
| GET | `/api/v1/channels/{id}/messages/search` | ✓ | Search the whole chat on Telegram (`q`, `kind`, `offsetId`, `limit`). |
| GET | `/api/v1/channels/{id}/messages/counts` | ✓ | Messages of each kind. |
| GET | `/api/v1/channels/{id}/topics` | ✓ | Topics of a group with topics; `topicId` on the message endpoints reads one. |
| GET | `/api/v1/channels/{id}/image` | ✓ | Channel avatar (image bytes). |
| GET | `/api/v1/channels/{id}/invitation` | ✓ | Invitation link. |
| POST | `/api/v1/channels/join` | ✓ | Join via invite hash. |

### Files (channel storage)

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/channels/{channelId}/files` | ✓ | Browse a folder. |
| GET | `/api/v1/channels/{channelId}/files/search` | ✓ | Search a subtree by name. |
| GET | `/api/v1/channels/{channelId}/files/{fileId}` | ✓ | One entry. |
| GET | `/api/v1/channels/{channelId}/files/stats` | ✓ | Recursive stats of a subtree. |
| POST | `/api/v1/channels/{channelId}/files/folders` | ✓ | Create a folder. |
| PUT | `/api/v1/channels/{channelId}/files/{fileId}/name` | ✓ | Rename. |
| POST | `/api/v1/channels/{channelId}/files/delete` | ✓ | Delete (also frees Telegram storage). |
| POST | `/api/v1/channels/{channelId}/files/delete-operations` | ✓ | Delete in the background with progress → `{ operationId }`. |
| POST | `/api/v1/channels/{channelId}/files/copy` | ✓ | Copy within the channel. |
| POST | `/api/v1/channels/{channelId}/files/move` | ✓ | Move within the channel. |
| POST | `/api/v1/channels/{channelId}/files/upload` | ✓ | Direct multipart upload to Telegram. |
| GET | `/api/v1/channels/{channelId}/files/export` | ✓ | Export the index (JSON). |
| POST | `/api/v1/channels/{channelId}/files/import` | ✓ | Import an index (returns `importId`; progress on `/hubs/events`). |
| POST | `/api/v1/channels/{channelId}/files/preload` | ✓ | Download files into the server cache ahead of playback. |
| GET | `/api/v1/channels/{channelId}/files/{fileId}/content` | ✓ | The bytes (`disposition=inline\|attachment`, `collectionId`), range-capable. |
| GET | `/api/v1/channels/{channelId}/files/{fileId}/stream` | ✓ | Video playback, transcoded to MP4 when needed. |
| GET | `/api/v1/channels/{channelId}/files/{fileId}/transcoded` | ✓ | Audio transcoded to MP3/AAC (`format`, `bitrate`, `collectionId`), range-capable; `501` without FFmpeg. |
| GET | `/api/v1/channels/{channelId}/messages/{messageId}/thumbnail` | ✓ | JPEG thumbnail of a photo/video message (cached). |
| GET | `/api/v1/channels/{channelId}/messages/{messageId}/content` | ✓ | The attachment of a message, without indexing it (`disposition=inline\|attachment`), range-capable. |

Browse, search, details and stats accept `collectionId` to read a shared collection.

### Search

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/search` | | Global name search in every channel index and the local storage (`q`, `filter`, `scope`, `limit`). |

### Transfers

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/transfers` | | Full snapshot (= hub `TransfersSnapshot`). |
| GET | `/api/v1/transfers/summary` | | Counters + speeds (= hub `TransferSummary`). |
| GET | `/api/v1/transfers/speed-history` | | Speed samples for charts. |
| GET | `/api/v1/transfers/downloads` | | List downloads (`queued`). |
| GET | `/api/v1/transfers/uploads` | | List uploads (`queued`). |
| GET | `/api/v1/transfers/tasks` | | List batch tasks. |
| GET | `/api/v1/transfers/{id}` | | One transfer. |
| POST | `/api/v1/transfers/downloads` | ✓ | Download channel files to the server. |
| POST | `/api/v1/transfers/uploads` | ✓ | Upload server files to a channel. |
| POST | `/api/v1/transfers/uploads/preview` | | Dry run of an upload: new / replaced / skipped files, bytes, folders, optional duplicates. |
| POST | `/api/v1/transfers/messages` | ✓ | Download media from raw messages. |
| POST | `/api/v1/transfers/downloads/pause` | | Pause all downloads. |
| POST | `/api/v1/transfers/downloads/resume` | | Resume the download queue. |
| POST | `/api/v1/transfers/downloads/stop` | | Stop + empty the download queue. |
| POST | `/api/v1/transfers/{id}/pause` | | Pause one download. |
| POST | `/api/v1/transfers/{id}/cancel` | | Cancel one transfer. |
| POST | `/api/v1/transfers/{id}/retry` | | Retry a transfer. |
| POST | `/api/v1/transfers/clear` | | Remove finished entries (`scope`, `states`). |
| POST | `/api/v1/transfers/queue/clear` | | Empty a queue (`scope`). |
| GET | `/api/v1/transfers/persisted` | | List persisted transfers. |
| DELETE | `/api/v1/transfers/persisted/{internalId}` | | Delete one persisted transfer. |
| DELETE | `/api/v1/transfers/persisted` | | Delete all persisted transfers. |
| DELETE | `/api/v1/transfers/{id}` | | Remove one finished/queued entry from the lists (409 while running). |

### Local files

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/local` | | Browse a directory. |
| GET | `/api/v1/local/info` | | Entry metadata. |
| GET | `/api/v1/local/size` | | Recursive size + type breakdown. |
| POST | `/api/v1/local/folders` | | Create a directory. |
| POST | `/api/v1/local/rename` | | Rename. |
| POST | `/api/v1/local/delete` | | Delete (recursive). |
| POST | `/api/v1/local/delete-operations` | | Delete in the background with progress → `{ operationId }`. |
| GET | `/api/v1/delete-operations` | | Running and recent (10 min) delete operations. |
| GET | `/api/v1/delete-operations/{id}` | | One delete operation (`ApiDeleteOperationDto`). |
| POST | `/api/v1/delete-operations/{id}/cancel` | | Cancel a delete operation (409 when finished). |
| GET | `/api/v1/local/download` | | Download a local file (range-capable). |
| GET | `/api/v1/local/transcoded` | | Local audio transcoded to MP3/AAC (`path`, `format`, `bitrate`), range-capable; `501` without FFmpeg. |
| POST | `/api/v1/local/upload` | | Store an uploaded file locally. |
| POST | `/api/v1/local/cache/clear` | | Empty the streaming cache. |
| POST | `/api/v1/local/copy` | | Copy entries into a folder (`overwrite`). |
| POST | `/api/v1/local/move` | | Move entries into a folder (`overwrite`). |

### Playlists

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/playlists` | | List playlists. |
| GET | `/api/v1/playlists/{id}` | | One playlist. |
| POST | `/api/v1/playlists` | | Create. |
| PUT | `/api/v1/playlists/{id}` | | Update. |
| DELETE | `/api/v1/playlists/{id}` | | Delete. |
| POST | `/api/v1/playlists/{id}/tracks` | | Append a track. |
| DELETE | `/api/v1/playlists/{id}/tracks/{fileId}` | | Remove a track. |
| PUT | `/api/v1/playlists/{id}/tracks/order` | | Reorder. |
| POST | `/api/v1/playlists/{id}/download` | ✓ | Download the playlist to disk. |

### Player data

Shared favourites, history and resume positions (`player.sync`, see [player.md](player.md)).

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/player/favorites` | | Favourites, newest first (`page`, `pageSize` 1-500, default 100). |
| GET | `/api/v1/player/favorites/keys` | | Every favourite key (`string[]`). |
| PUT | `/api/v1/player/favorites` | | Add / refresh a favourite (idempotent). |
| DELETE | `/api/v1/player/favorites?key=` | | Remove a favourite (`204`). |
| POST | `/api/v1/player/history` | | Record a play (`201`; keeps the latest 2000). |
| GET | `/api/v1/player/history` | | Plays, newest first (`limit`, `before`). |
| GET | `/api/v1/player/history/top` | | Most played (`limit`, `days`). |
| DELETE | `/api/v1/player/history` | | Clear the history (`204`). |
| PUT | `/api/v1/player/resume` | | Save a resume position (deleted when finished). |
| GET | `/api/v1/player/resume?key=` | | One resume position (`404` when none). |
| GET | `/api/v1/player/resume/list` | | Resume positions, most recent first (`limit`). |
| DELETE | `/api/v1/player/resume?key=` | | Delete a resume position (`204`). |

### Audio

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/audio/transcode/info` | | FFmpeg availability, formats and bitrates of the `transcoded` endpoints. |

### Shares

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/shares` | ✓ | List shared collections. |
| GET | `/api/v1/shares/{id}` | ✓ | One shared collection. |
| GET | `/api/v1/shares/export` | ✓ | Build a share payload. |
| POST | `/api/v1/shares/import` | ✓ | Import a share (JSON or `.tfm` multipart; returns `importId`). |
| DELETE | `/api/v1/shares/{id}` | ✓ | Delete a shared collection. |
| POST | `/api/v1/shares/strm` | ✓ | Export `.strm` files. |

### Library

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/library/items` | | Movies and series (filters, sorting, paging). |
| GET | `/api/v1/library/items/{id}` | | Item detail: files or seasons/episodes, watch state, next up. |
| GET | `/api/v1/library/continue` | | Files with playback in progress. |
| GET | `/api/v1/library/up-next` | | The next episode of each series being followed. |
| GET | `/api/v1/library/random` | | A title at random among the filters (unwatched by default). |
| GET | `/api/v1/library/people/{personId}` | | A person (TMDB id) and the titles of the library they are in. |
| GET | `/api/v1/library/collections/{collectionId}` | | A saga: every movie of it, owned or not. |
| GET | `/api/v1/library/recent` | | Recently added items. |
| GET | `/api/v1/library/genres` | | Genres with counts. |
| GET | `/api/v1/library/stats` | | Settings summary, providers, counts, last scan. |
| GET | `/api/v1/library/files` | | Files by identification status (review queue), kind, channel and folder rule. |
| GET | `/api/v1/library/files/facets` | | How many files of a status each kind, channel and folder rule keeps. |
| GET | `/api/v1/library/files/{channelId}/{fileId}` | | One file as the library sees it. |
| GET | `/api/v1/library/images/{key}` | | Cached poster/backdrop/still (`?size=`), long-lived cache headers, `304` on revalidation. |
| POST | `/api/v1/library/scan` | | Start a scan of everything, a channel (`channelId`) or some folders (`folders`) (202 / 409). |
| GET | `/api/v1/library/scan` | | Scan state (persisted). |
| DELETE | `/api/v1/library/scan` | | Cancel the scan. |
| GET | `/api/v1/library/providers` | | Providers and their configuration (masked keys). |
| GET | `/api/v1/library/providers/search` | | Search providers by `q`/`kind`/`year` or `imdbId`. |
| PUT | `/api/v1/library/files/{channelId}/{fileId}/match` | | Identify a file by hand (locks it). |
| DELETE | `/api/v1/library/files/{channelId}/{fileId}/match` | | Drop a file's identification. |
| POST | `/api/v1/library/files/{channelId}/{fileId}/ignore` | | Keep a file out of the library. |
| DELETE | `/api/v1/library/files/{channelId}/{fileId}/ignore` | | Put it back. |
| PUT | `/api/v1/library/items/{id}/identify` | | Move every file of an item to another title. |
| GET | `/api/v1/library/folders` | | Videos of a folder (`channelId`, `path`) and the series assigned to it. |
| PUT | `/api/v1/library/folders/series` | | Every video of a folder is an episode of one series. |
| DELETE | `/api/v1/library/folders/series` | | Remove the rule of a folder (`channelId`, `path`). |
| POST | `/api/v1/library/items/{id}/refresh` | | Re-download metadata and episodes. |
| GET | `/api/v1/library/watch/{channelId}/{fileId}` | | Playback progress of a file. |
| PUT | `/api/v1/library/watch/{channelId}/{fileId}` | | Save playback progress. |
| DELETE | `/api/v1/library/watch/{channelId}/{fileId}` | | Forget the progress. |
| POST | `/api/v1/library/watch/{channelId}/{fileId}/watched` | | Mark watched. |
| DELETE | `/api/v1/library/watch/{channelId}/{fileId}/watched` | | Mark not watched. |
| POST | `/api/v1/library/items/{id}/watched` | | Mark an item (or a season) watched. |
| DELETE | `/api/v1/library/items/{id}/watched` | | Mark an item (or a season) not watched. |
| GET | `/api/v1/library/watch/history` | | Watched files, most recent first. |
| GET | `/api/v1/library/channel-folders` | | Folder paths of a channel (`channelId`), for the folder rules picker. |

### Configuration

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/config` | | Read configuration. |
| PATCH | `/api/v1/config` | | Partial update. |

### System

| Method | Path | Sess. | Description |
| --- | --- | :---: | --- |
| GET | `/api/v1/system/ping` | | Liveness + key check. |
| GET | `/api/v1/system/info` | | Identity, versions, readiness. |
| GET | `/api/v1/system/setup` | | First-run wizard progress. |
| GET | `/api/v1/system/metrics` | | CPU/memory/disk usage. |
| GET | `/api/v1/system/logs` | | Query logs. |
| GET | `/api/v1/system/logs/loggers` | | Distinct logger names. |
| GET | `/api/v1/system/logs/versions` | | App versions in the log store. |
| DELETE | `/api/v1/system/logs` | | Delete old logs. |
| GET | `/api/v1/system/databases` | | List channel indexes + size. |
| GET | `/api/v1/system/databases/{channelId}/analysis` | | Folder-path integrity check. |
| POST | `/api/v1/system/databases/{channelId}/repair` | | Repair folder paths. |
| POST | `/api/v1/system/maintenance/cleanup-tasks` | | Drop stale persisted tasks. |
| POST | `/api/v1/system/setup/test-mongo` | | Wizard: test a MongoDB connection (409 once set up). |
| POST | `/api/v1/system/setup/test-telegram` | | Wizard: validate Telegram API id/hash (409 once set up). |
| POST | `/api/v1/system/setup` | | Wizard: save MongoDB and/or Telegram settings (409 once set up). |
| POST | `/api/v1/system/setup/complete` | | Wizard: mark the setup as finished (409 once set up). |
| POST | `/api/v1/system/restart` | | Graceful stop; Docker/systemd restarts it. |
| GET | `/api/v1/system/image-cache` | | Size of the avatar + thumbnail caches. |
| DELETE | `/api/v1/system/image-cache` | | Empty them. |
| GET | `/api/v1/system/orphaned-favorites` | ✓ | Favourite channels no longer reachable. |
| POST | `/api/v1/system/orphaned-favorites` | ✓ | Remove them. |
| GET | `/api/v1/system/ffmpeg` | | FFmpeg availability and version. |
| GET | `/api/v1/system/version` | | Current version vs latest GitHub release/dev build. |

### SignalR hub `/hubs/transfers`

| Direction | Name | Payload |
| --- | --- | --- |
| Server → client | `TransfersSnapshot` | `TransfersSnapshotDto` |
| Server → client | `TransferSummary` | `TransferSummaryDto` |
| Server → client | `SpeedHistoryPoint` | `SpeedPointDto`, `SpeedPointDto` |
| Client → server | `GetSnapshot()` | → `TransfersSnapshotDto` |
| Client → server | `GetSummary()` | → `TransferSummaryDto` |
| Client → server | `GetSpeedHistory()` | → `SpeedHistoryDto` |
| Client → server | `MuteSnapshots()` / `UnmuteSnapshots()` | – |
| Client → server | `MuteSpeedHistory()` / `UnmuteSpeedHistory()` | – |

### SignalR hub `/hubs/events`

| Direction | Name | Payload |
| --- | --- | --- |
| Server → client | `Notification` | `NotificationEventDto` |
| Server → client | `ChannelRefreshed` | `ChannelRefreshedEventDto` |
| Server → client | `ChannelRefreshProgress` | `ChannelRefreshProgressEventDto` |
| Server → client | `ImportProgress` | `ImportProgressEventDto` |
| Server → client | `AuthState` | `AuthStateEventDto` |
| Server → client | `LibraryScan` | `LibraryScanEventDto` |
| Server → client | `DeleteProgress` | `ApiDeleteOperationDto` |
| Server → client | `PlayerDataChanged` | `PlayerDataChangedEventDto` |
| Server → client | `Metrics` | `SystemMetricsDto` (subscribers only) |
| Client → server | `GetAuthState()` | → `AuthStateEventDto` |
| Client → server | `SubscribeMetrics()` / `UnsubscribeMetrics()` | – |

---

## Data models

Field casing in JSON is camelCase. Types below use TypeScript notation.

### Envelope

```ts
interface ApiResult<T> {
  success: boolean;
  data: T | null;
  error: { code: string; message: string; detail?: string } | null;
  message?: string;
  page?: PageInfo;
}
interface PageInfo {
  page: number; pageSize: number; totalItems: number;
  totalPages: number; hasNext: boolean; hasPrevious: boolean;
}
```

### Auth

```ts
interface AuthStatusDto { step: "phone"|"vc"|"pass"|"ok"|"setup_required"; isAuthenticated: boolean; isConfigured: boolean; user: TelegramUserDto|null; }
interface TelegramUserDto { id: number; username?: string; firstName?: string; lastName?: string; phone?: string; isPremium: boolean; }
interface QrLoginDto { sessionId: string; loginUrl?: string; qrImageBase64?: string; status: "waiting"|"password_required"|"authenticated"|"cancelled"|"error"; error?: string; }
```

### Channels

```ts
interface ApiChannelDto { id: number; name: string; type: "channel"|"group"|"chat"; isOwner: boolean; isFavorite: boolean; isHidden: boolean; imageUrl: string; hasDatabase: boolean; }
interface ApiChannelDetailDto extends ApiChannelDto {
  fileCount: number; folderCount: number; totalSize: number; totalSizeText: string;
  audioCount: number; videoCount: number; photoCount: number; documentCount: number;
  isRefreshing: boolean; canRefresh: boolean;
}
interface ApiChannelsWithFoldersDto { folders: ApiChannelFolderDto[]; ungrouped: ApiChannelDto[]; totalChannels: number; }
interface ApiChannelFolderDto { id: number; title: string; iconEmoji?: string; channels: ApiChannelDto[]; channelCount: number; }
interface ApiChatMessageDto { id: number; date: string; text?: string; hasMedia: boolean; mediaType?: "photo"|"video"|"audio"|"document"; fileName?: string; fileSize: number; mimeType?: string; from?: string; duration?: number; title?: string; performer?: string; }
```

### Files

```ts
interface ApiFileDto {
  id: string; name: string; path: string; parentId?: string;
  isFile: boolean; hasChildren: boolean;
  size: number; sizeText: string; type: string; category: string;
  dateCreated: string; dateModified: string;
  messageId?: number; isSplit: boolean; md5Hash?: string; xxHash?: string;
  streamUrl?: string; downloadUrl?: string;          // legacy URLs, kept for old clients
  contentUrl?: string;          // v1, inline, range-capable
  contentDownloadUrl?: string;  // v1, Content-Disposition: attachment
  playbackUrl?: string;         // v1, audio/video only (transcoding stream when needed)
  thumbnailUrl?: string;        // v1, photos/videos backed by one message
}
interface ApiFolderContentsDto {
  channelId?: string; currentPath: string; currentFolderId?: string;
  parentPath?: string; parentFolderId?: string; folderName: string;
  items: ApiFileDto[]; stats: ApiFolderStatsDto; breadcrumbs: ApiBreadcrumbDto[];
}
interface ApiFolderStatsDto { folderCount: number; fileCount: number; audioCount: number; videoCount: number; photoCount: number; documentCount: number; totalSize: number; totalSizeText: string; }
interface ApiBreadcrumbDto { name: string; path: string; folderId?: string; }
```

### Transfers

```ts
interface TransferDto {
  id: string; kind: "download"|"upload"|"task"; action: string;
  state: "Error"|"Pending"|"Canceled"|"Paused"|"Completed"|"Working";
  isQueued: boolean; name: string; path?: string;
  channelId?: string; channelName?: string;
  size: number; transmitted: number; sizeText: string; transmittedText: string; progress: number;
  createdAt: string; startedAt?: string; endedAt?: string;
  totalItems?: number; executedItems?: number; isUpload?: boolean; fromPath?: string; toPath?: string;
  bytesPerSecond?: number; secondsLeft?: number; connections?: number;
  connectionsReason?: "multi"|"disabled"|"too-small"|"unavailable"|"fallback"|"not-supported";
  taskId?: string; pendingItems?: number; pendingBytes?: number;
}
interface TransfersSnapshotDto { downloads: TransferDto[]; queuedDownloads: TransferDto[]; uploads: TransferDto[]; queuedUploads: TransferDto[]; tasks: TransferDto[]; summary: TransferSummaryDto; }
interface TransferSummaryDto {
  activeDownloads: number; queuedDownloads: number; activeUploads: number; queuedUploads: number;
  activeTasks: number; totalTasks: number;
  downloadSpeed: string; uploadSpeed: string; downloadBytesPerSecond: number; uploadBytesPerSecond: number;
  downloadsPaused: boolean; isWorking: boolean;
}
interface SpeedPointDto { time: string; bytesPerSecond: number; speedText: string; activeFiles: string[]; }
interface SpeedHistoryDto { download: SpeedPointDto[]; upload: SpeedPointDto[]; intervalSeconds: number; windowSeconds: number; }
interface TransferAcceptedDto { accepted: number; skipped: string[]; taskId?: string; }
interface PersistedTaskDto { id: string; internalId: string; type: string; state: string; name?: string; channelId?: string; channelName?: string; totalSize: number; transmittedBytes: number; progress: number; sourcePath?: string; destinationPath?: string; creationDate: string; lastUpdated: string; retryCount: number; lastError?: string; }
```

### Playlists

```ts
interface PlaylistModel { id: string; name: string; description?: string; tracks: PlaylistTrackModel[]; dateCreated: string; dateModified: string; trackCount: number; }
interface PlaylistTrackModel { fileId: string; channelId: string; channelName: string; fileName: string; filePath: string; fileType: string; fileSize: number; order: number; directUrl?: string; isLocalFile: boolean; dateAdded: string; }
```

### Player data

```ts
interface ApiPlayerTrackDto { key: string; channelId: string | null; fileId: string | null; isLocalFile: boolean; filePath: string | null; fileName: string; channelName: string | null; title: string | null; artist: string | null; album: string | null; duration: number | null; fileSize: number | null; }
interface ApiPlayerFavoriteDto extends ApiPlayerTrackDto { addedAt: string; }
interface ApiPlayerFavoritesPageDto { items: ApiPlayerFavoriteDto[]; total: number; page: number; pageSize: number; }
interface ApiPlayerHistoryEntryDto { id: string; track: ApiPlayerTrackDto; playedAt: string; positionSeconds: number | null; completed: boolean; }
interface ApiPlayerHistoryPageDto { items: ApiPlayerHistoryEntryDto[]; hasMore: boolean; }
interface ApiPlayerTopTrackDto { track: ApiPlayerTrackDto; playCount: number; lastPlayedAt: string; }
interface ApiPlayerResumeDto { track: ApiPlayerTrackDto; positionSeconds: number; durationSeconds: number; updatedAt: string; finished: boolean; }
interface PlayerDataChangedEventDto { kind: "favorites" | "history" | "resume"; key: string | null; }
interface ApiAudioTranscodeInfoDto { ffmpegAvailable: boolean; formats: string[]; defaultFormat: string; defaultBitrate: number; minBitrate: number; maxBitrate: number; bitrates: number[]; }
```

### Library

```ts
interface ApiLibraryItemDto { id: string; kind: "movie" | "series"; title: string; originalTitle?: string; year?: number; overview?: string; genres: string[]; rating?: number; voteCount?: number; runtime?: number; posterUrl?: string; backdropUrl?: string; provider: string; providerId: string; imdbId?: string; externalIds: Record<string, string>; locked: boolean; fileCount: number; channelIds: number[]; seasonCount: number; addedAt: string; watch: ApiWatchSummaryDto; }
interface ApiLibraryItemDetailDto extends ApiLibraryItemDto { tagline?: string; status?: string; files: ApiLibraryFileDto[]; seasons: ApiLibrarySeasonDto[]; nextUp?: ApiLibraryEpisodeDto; resume?: ApiLibraryFileDto; }
interface ApiLibrarySeasonDto { number: number; name?: string; overview?: string; posterUrl?: string; episodeCount?: number; episodes: ApiLibraryEpisodeDto[]; episodesWatched: number; }
interface ApiLibraryEpisodeDto { season: number; number: number; title?: string; overview?: string; stillUrl?: string; airDate?: string; runtime?: number; rating?: number; files: ApiLibraryFileDto[]; watch?: ApiWatchStateDto; completed: boolean; }
interface ApiLibraryFileDto { channelId: number; fileId: string; fileName: string; folderPath: string; size: number; sizeText: string; status: "matched" | "review" | "unmatched" | "ignored"; confidence: number; matchSource: "auto" | "manual"; locked: boolean; parsed: { title: string; year?: number; season?: number; episode?: number; isSeries: boolean; source: string }; itemId?: string; kind?: string; season?: number; episode?: number; file: ApiFileDto; watch?: ApiWatchStateDto; item?: ApiLibraryItemDto; scannedAt: string; error?: string; }
interface ApiWatchStateDto { channelId: number; fileId: string; fileName?: string; itemId?: string; season?: number; episode?: number; positionMs: number; durationMs: number; progress: number; completed: boolean; playCount: number; firstPlayedAt: string; lastPlayedAt: string; }
interface ApiWatchSummaryDto { completed: boolean; inProgress: boolean; positionMs: number; durationMs: number; progress: number; episodesTotal: number; episodesWatched: number; lastPlayedAt?: string; }
interface ApiProviderCandidateDto { provider: string; providerId: string; kind: string; title: string; originalTitle?: string; year?: number; overview?: string; posterUrl?: string; imdbId?: string; }
interface ApiLibraryProviderDto { id: string; name: string; website: string; keyUrl: string; requiresKey: boolean; supportsEpisodes: boolean; supportsImages: boolean; supportsLanguage: boolean; enabled: boolean; hasKey: boolean; apiKeyMasked?: string; priority: number; }
interface ApiLibraryScanStateDto { running: boolean; cancelled: boolean; startedAt?: string; finishedAt?: string; scope: string; force: boolean; channelsTotal: number; channelsScanned: number; currentChannel?: string; filesSeen: number; filesToProcess: number; filesProcessed: number; filesNew: number; filesRemoved: number; matched: number; review: number; unmatched: number; failed: number; error?: string; }
interface ApiLibraryStatsDto { enabled: boolean; language: string; autoScan: boolean; watchedThreshold: number; providers: ApiLibraryProviderDto[]; ready: boolean; movies: number; series: number; files: Record<string, number>; inProgress: number; scan?: ApiLibraryScanStateDto; }
```

### System & config

```ts
interface ServerInfoDto { product: string; version: string; apiVersion: string; serverTimeUtc: string; mongoConnected: boolean; telegramConfigured: boolean; telegramAuthenticated: boolean; setupComplete: boolean; transfersHubPath: string; requiresApiKey: boolean; }
interface SystemMetricsDto { systemCpuUsage: number; appCpuUsage: number; processorCount: number; totalMemoryBytes: number; usedMemoryBytes: number; availableMemoryBytes: number; memoryUsagePercent: number; appMemoryBytes: number; tempFolderPath?: string; tempFolderSizeBytes: number; diskTotalBytes: number; diskUsedBytes: number; diskFreeBytes: number; diskUsagePercent: number; }
interface AppConfigDto { /* see system-and-config.md; PATCH with UpdateConfigRequest (all fields optional) */ }
interface LogEntryDto { id: string; timestamp: string; level?: string; message?: string; logger?: string; exception?: string; version?: string; }
interface SharedCollectionDto { id: string; name?: string; description?: string; channelId?: string; collectionId?: string; dateCreated: string; dateModified: string; }
```

## Request bodies (quick list)

| Endpoint | Body |
| --- | --- |
| `POST /auth/login` | `{ value: string; isPhone?: boolean }` |
| `POST /auth/qr/{sessionId}/password` | `{ password: string }` |
| `POST /channels` | `{ title: string; about?: string; createDatabase?: boolean }` |
| `POST /channels/{id}/leave` | `{ deleteLocalDatabase?: boolean; deleteOnTelegram?: boolean }` |
| `POST /channels/{id}/refresh` | `{ includeDocuments?, includeAudio?, includeVideo?, includePhotos?, force? }` |
| `POST …/files/folders` | `{ path: string; name: string }` |
| `PUT …/files/{fileId}/name` | `{ newName: string }` |
| `POST …/files/delete` · `/delete-operations` | `{ ids: string[] }` |
| `POST …/files/copy` · `/move` | `{ ids: string[]; targetPath?: string; targetFolderId?: string }` |
| `POST /transfers/downloads` | `{ channelId: string; fileIds: string[]; targetPath?: string; sharedCollectionId?: string }` |
| `POST /transfers/uploads` | `{ channelId: string; localPaths: string[]; targetPath?: string }` |
| `POST /transfers/uploads/preview` | `{ channelId: string; localPaths: string[]; targetPath?: string; findDuplicates?: boolean; maxItems?: number }` |
| `POST /transfers/messages` | `{ chatId: number; messageIds: number[]; targetPath?: string }` |
| `POST /local/folders` | `{ path: string; name: string }` |
| `POST /local/rename` | `{ path: string; newName: string }` |
| `POST /local/delete` · `/local/delete-operations` | `{ paths: string[] }` |
| `POST /local/copy` · `/local/move` | `{ paths: string[]; targetPath: string; overwrite?: boolean }` |
| `POST …/files/preload` | `{ fileIds: string[] }` |
| `POST /system/setup/test-mongo` | `{ connectionString: string }` |
| `POST /system/setup/test-telegram` | `{ apiId: string; apiHash: string }` |
| `POST /system/setup` | `{ mongoConnectionString?: string; apiId?: string; apiHash?: string }` |
| `POST /playlists` · `PUT /playlists/{id}` | `PlaylistModel` |
| `POST /playlists/{id}/tracks` | `PlaylistTrackModel` |
| `PUT /playlists/{id}/tracks/order` | `string[]` (file ids in order) |
| `PUT /player/favorites` | `ApiPlayerTrackDto` (`key` optional) |
| `POST /player/history` | `{ track: ApiPlayerTrackDto; playedAt?: string; positionSeconds?: number; completed?: boolean }` |
| `PUT /player/resume` | `{ track: ApiPlayerTrackDto; positionSeconds: number; durationSeconds: number }` |
| `POST /shares/import` | `{ share: ShareFilesModel }` or multipart `file` (`.tfm`) |
| `POST /shares/strm` | `{ path: string; host?: string; destinationFolder?: string }` |
| `PATCH /config` | `UpdateConfigRequest` (all fields optional) |

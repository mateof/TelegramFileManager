// Cue sheets and Telegram audio details (mirrors Models/Api/AudioDtos.cs)
import type { ApiFileDto } from './files';

/** A cue sheet read and matched with the audio files next to it. */
export interface ApiCueSheetDto {
  /** Id of the cue sheet (entry id, or relative path for local files). */
  id: string;
  name: string;
  /** Album title (`TITLE` before the first track). */
  title?: string | null;
  /** Album performer. */
  performer?: string | null;
  /** `REM DATE`. */
  date?: string | null;
  /** `REM GENRE`. */
  genre?: string | null;
  tracks: ApiCueTrackDto[];
  /** `FILE` names with no matching audio file in the folder; their tracks have no `file`. */
  missingFiles: string[];
}

/** One track of a cue sheet: a slice of an audio file. */
export interface ApiCueTrackDto {
  number: number;
  title?: string | null;
  /** The track performer, or the album one. */
  performer?: string | null;
  /** Where the track starts in the file, in seconds. */
  start: number;
  /** Where it ends, in seconds; null for the last track of a file (plays to the end). */
  end?: number | null;
  /** The file name as written in the cue sheet. */
  fileName: string;
  /** The audio file holding the track, with its URLs; null when it was not found. */
  file: ApiFileDto | null;
}

/** The audio details Telegram keeps for a document, read without downloading it. */
export interface ApiAudioInfoDto {
  fileId: string;
  /** The message that holds the file (first part of a split file). */
  messageId?: number | null;
  /** Seconds, when Telegram knows it. */
  duration?: number | null;
  title?: string | null;
  performer?: string | null;
  /** The document has a thumbnail (the album cover for music). */
  hasCover: boolean;
  /** Thumbnail URL when `hasCover`. */
  coverUrl?: string | null;
}

/** Body of `POST /api/v1/channels/{channelId}/files/audio-info`. */
export interface AudioInfoRequest {
  /** Entry ids (up to 500). */
  fileIds: string[];
  /** Read the entries from this shared collection. */
  collectionId?: string;
}

/** Query of `GET /api/v1/channels/{channelId}/files/{fileId}/cue`. */
export interface CueSheetQuery {
  collectionId?: string;
}

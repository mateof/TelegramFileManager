namespace TelegramDownloader.Models.Api
{
    /// <summary>A cue sheet read and matched with the audio files next to it.</summary>
    public class ApiCueSheetDto
    {
        /// <summary>Id of the cue sheet (entry id, or relative path for local files).</summary>
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        /// <summary>Album title (<c>TITLE</c> before the first track).</summary>
        public string? Title { get; set; }
        /// <summary>Album performer.</summary>
        public string? Performer { get; set; }
        /// <summary><c>REM DATE</c>.</summary>
        public string? Date { get; set; }
        /// <summary><c>REM GENRE</c>.</summary>
        public string? Genre { get; set; }
        public List<ApiCueTrackDto> Tracks { get; set; } = new();
        /// <summary><c>FILE</c> names with no matching audio file in the folder; their tracks have no <c>file</c>.</summary>
        public List<string> MissingFiles { get; set; } = new();
    }

    /// <summary>One track of a cue sheet: a slice of an audio file.</summary>
    public class ApiCueTrackDto
    {
        public int Number { get; set; }
        public string? Title { get; set; }
        /// <summary>The track performer, or the album one.</summary>
        public string? Performer { get; set; }
        /// <summary>Where the track starts in the file, in seconds.</summary>
        public double Start { get; set; }
        /// <summary>Where it ends, in seconds; null for the last track of a file (plays to the end).</summary>
        public double? End { get; set; }
        /// <summary>The file name as written in the cue sheet.</summary>
        public string FileName { get; set; } = string.Empty;
        /// <summary>The audio file holding the track, with its URLs; null when it was not found.</summary>
        public ApiFileDto? File { get; set; }
    }

    /// <summary>The audio details Telegram keeps for a document, read without downloading it.</summary>
    public class ApiAudioInfoDto
    {
        public string FileId { get; set; } = string.Empty;
        /// <summary>The message that holds the file (first part of a split file).</summary>
        public int? MessageId { get; set; }
        /// <summary>Seconds, when Telegram knows it.</summary>
        public int? Duration { get; set; }
        public string? Title { get; set; }
        public string? Performer { get; set; }
        /// <summary>
        /// The document has a thumbnail (the album cover for music), served by
        /// <c>GET /api/v1/channels/{id}/messages/{messageId}/thumbnail</c>.
        /// </summary>
        public bool HasCover { get; set; }
        /// <summary>Thumbnail URL when <see cref="HasCover"/>.</summary>
        public string? CoverUrl { get; set; }
    }

    public class AudioInfoRequest
    {
        /// <summary>Entry ids (up to 500).</summary>
        public List<string> FileIds { get; set; } = new();
        /// <summary>Read the entries from this shared collection.</summary>
        public string? CollectionId { get; set; }
    }
}

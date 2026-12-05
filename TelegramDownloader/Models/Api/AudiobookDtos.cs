using TelegramDownloader.Models.Audiobooks;

namespace TelegramDownloader.Models.Api
{
    /// <summary>Listening progress of a book, on the timeline of the whole book (every track one after the other).</summary>
    public class ApiAudiobookProgressDto
    {
        public long PositionMs { get; set; }
        public long DurationMs { get; set; }
        /// <summary>0-1.</summary>
        public double Progress { get; set; }
        public bool Finished { get; set; }
        public DateTime? FinishedAt { get; set; }
        /// <summary>The last playback speed, so every client starts at it.</summary>
        public double? Speed { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime LastPlayedAt { get; set; }

        public static ApiAudiobookProgressDto? From(AudiobookProgress? p) => p == null ? null : new()
        {
            PositionMs = p.PositionMs,
            DurationMs = p.DurationMs,
            Progress = p.Progress,
            Finished = p.Finished,
            FinishedAt = p.FinishedAt,
            Speed = p.Speed,
            StartedAt = p.StartedAt,
            LastPlayedAt = p.LastPlayedAt
        };
    }

    /// <summary>An audiobook in a list.</summary>
    public class ApiAudiobookDto
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Subtitle { get; set; }
        public List<string> Authors { get; set; } = new();
        public List<string> Narrators { get; set; } = new();
        public List<AudiobookSeriesRef> Series { get; set; } = new();
        public int? Year { get; set; }
        public string? Language { get; set; }
        /// <summary>Cover served by this server (provider cover cached, or the Telegram cover of the audio).</summary>
        public string? CoverUrl { get; set; }
        /// <summary>Sum of the tracks; 0 when Telegram does not know it yet.</summary>
        public long DurationMs { get; set; }
        public long Size { get; set; }
        public int TrackCount { get; set; }
        public int ChapterCount { get; set; }
        /// <summary><c>matched</c>, <c>review</c>, <c>unmatched</c> or <c>ignored</c>.</summary>
        public string Status { get; set; } = string.Empty;
        public double Confidence { get; set; }
        /// <summary>Identified (or ignored) by hand: scans leave it alone.</summary>
        public bool Locked { get; set; }
        public string? Provider { get; set; }
        public long ChannelId { get; set; }
        public string FolderPath { get; set; } = "/";
        public DateTime CreatedAt { get; set; }
        public ApiAudiobookProgressDto? Progress { get; set; }
    }

    /// <summary>One audio file of a book.</summary>
    public class ApiAudiobookTrackDto
    {
        public int Index { get; set; }
        public string FileId { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string? Title { get; set; }
        public long Size { get; set; }
        public long DurationMs { get; set; }
        /// <summary>Where the track starts on the book timeline.</summary>
        public long StartMs { get; set; }
        public bool IsSplit { get; set; }
        public int? MessageId { get; set; }
        /// <summary>The original file (ranges supported).</summary>
        public string ContentUrl { get; set; } = string.Empty;
        /// <summary>What to play: the content URL, or a transcoded copy for formats browsers do not play (WMA...).</summary>
        public string PlaybackUrl { get; set; } = string.Empty;
    }

    public class ApiAudiobookChapterDto
    {
        public int Index { get; set; }
        public string Title { get; set; } = string.Empty;
        public long StartMs { get; set; }
        public long EndMs { get; set; }
    }

    public class ApiAudiobookBookmarkDto
    {
        public string Id { get; set; } = string.Empty;
        public long PositionMs { get; set; }
        public string? Note { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>What the folder and file names say, before any provider.</summary>
    public class ApiAudiobookParsedDto
    {
        public string Title { get; set; } = string.Empty;
        public string? Author { get; set; }
        public string? Narrator { get; set; }
        public string? Series { get; set; }
        public string? Sequence { get; set; }
        public int? Year { get; set; }
    }

    /// <summary>A book with its tracks, chapters, bookmarks and progress.</summary>
    public class ApiAudiobookDetailDto : ApiAudiobookDto
    {
        public string? Description { get; set; }
        public string? Publisher { get; set; }
        public List<string> Genres { get; set; } = new();
        public double? Rating { get; set; }
        public string? ProviderId { get; set; }
        /// <summary><c>asin</c>, <c>isbn</c>, <c>itunes</c>, <c>google</c>, <c>openlibrary</c>...</summary>
        public Dictionary<string, string> ExternalIds { get; set; } = new();
        /// <summary><c>auto</c> or <c>manual</c>.</summary>
        public string MatchSource { get; set; } = string.Empty;
        /// <summary><c>embedded</c> (in the files), <c>files</c> (one per file), <c>audnexus</c> (Audible edition) or <c>none</c>.</summary>
        public string ChapterSource { get; set; } = string.Empty;
        public string? Error { get; set; }
        public ApiAudiobookParsedDto Parsed { get; set; } = new();
        public List<ApiAudiobookTrackDto> Tracks { get; set; } = new();
        public List<ApiAudiobookChapterDto> Chapters { get; set; } = new();
        public List<ApiAudiobookBookmarkDto> Bookmarks { get; set; } = new();
    }

    /// <summary>An author or a series, with how many books there are.</summary>
    public class ApiAudiobookGroupDto
    {
        public string Name { get; set; } = string.Empty;
        public int Count { get; set; }
        /// <summary>The cover of one of its books.</summary>
        public string? CoverUrl { get; set; }
        /// <summary>Series: book ids in reading order.</summary>
        public List<string> BookIds { get; set; } = new();
    }

    /// <summary>A book at a provider, to identify a book by hand.</summary>
    public class ApiBookCandidateDto
    {
        public string Provider { get; set; } = string.Empty;
        public string ProviderName { get; set; } = string.Empty;
        public string ProviderId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Subtitle { get; set; }
        public List<string> Authors { get; set; } = new();
        public List<string> Narrators { get; set; } = new();
        public List<AudiobookSeriesRef> Series { get; set; } = new();
        public int? Year { get; set; }
        public string? Language { get; set; }
        public string? CoverUrl { get; set; }
        public long? DurationMs { get; set; }
        public string? Link { get; set; }
        /// <summary>How well it fits the book names (0-1), when searched for a book.</summary>
        public double? Score { get; set; }
    }

    public class ApiAudiobookScanStateDto
    {
        public bool Running { get; set; }
        public bool Cancelled { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        public string Scope { get; set; } = "all";
        public bool Force { get; set; }
        public int ChannelsTotal { get; set; }
        public int ChannelsScanned { get; set; }
        public string? CurrentChannel { get; set; }
        public int BooksFound { get; set; }
        public int BooksToProcess { get; set; }
        public int BooksProcessed { get; set; }
        public int BooksNew { get; set; }
        public int BooksRemoved { get; set; }
        public int Matched { get; set; }
        public int Review { get; set; }
        public int Unmatched { get; set; }
        public int Failed { get; set; }
        public string? Error { get; set; }

        public static ApiAudiobookScanStateDto? From(AudiobookScanState? s) => s == null ? null : new()
        {
            Running = s.Running,
            Cancelled = s.Cancelled,
            StartedAt = s.StartedAt,
            FinishedAt = s.FinishedAt,
            Scope = s.Scope,
            Force = s.Force,
            ChannelsTotal = s.ChannelsTotal,
            ChannelsScanned = s.ChannelsScanned,
            CurrentChannel = s.CurrentChannel,
            BooksFound = s.BooksFound,
            BooksToProcess = s.BooksToProcess,
            BooksProcessed = s.BooksProcessed,
            BooksNew = s.BooksNew,
            BooksRemoved = s.BooksRemoved,
            Matched = s.Matched,
            Review = s.Review,
            Unmatched = s.Unmatched,
            Failed = s.Failed,
            Error = s.Error
        };
    }

    public class AudiobookScanRequest
    {
        /// <summary>Only this channel; omit for every library channel.</summary>
        public string? ChannelId { get; set; }
        /// <summary>Read and identify again every book, not only new and unidentified ones (manual identifications stay).</summary>
        public bool Force { get; set; }
    }

    public class AudiobookIdentifyRequest
    {
        public string Provider { get; set; } = string.Empty;
        public string ProviderId { get; set; } = string.Empty;
    }

    public class AudiobookProgressRequest
    {
        /// <summary>Position on the book timeline.</summary>
        public long PositionMs { get; set; }
        /// <summary>The whole book, when the client knows it better than the server.</summary>
        public long? DurationMs { get; set; }
        /// <summary>Omit to decide from the position (finished within the last 30 seconds).</summary>
        public bool? Finished { get; set; }
        public double? Speed { get; set; }
    }

    public class AudiobookBookmarkRequest
    {
        public long PositionMs { get; set; }
        public string? Note { get; set; }
    }

    public class AudiobookBookmarkUpdateRequest
    {
        public string? Note { get; set; }
    }

    /// <summary>A book provider and its settings (the key is masked).</summary>
    public class ApiBookProviderDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Website { get; set; } = string.Empty;
        public string KeyUrl { get; set; } = string.Empty;
        public bool RequiresKey { get; set; }
        public bool Enabled { get; set; }
        public int Priority { get; set; }
        public string? ApiKey { get; set; }
        public bool ApiKeySet { get; set; }
    }
}

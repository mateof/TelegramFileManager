using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using TelegramDownloader.Models.Library;

namespace TelegramDownloader.Models.Audiobooks
{
    /// <summary>Where the chapters of a book come from.</summary>
    public static class ChapterSource
    {
        /// <summary>Read from the file itself (MP4/M4B chapters, ID3 CHAP frames).</summary>
        public const string Embedded = "embedded";
        /// <summary>One chapter per audio file.</summary>
        public const string Files = "files";
        /// <summary>The Audible edition chapters (Audnexus), used when the duration agrees.</summary>
        public const string Audnexus = "audnexus";
        /// <summary>Nothing better: the whole book is one chapter.</summary>
        public const string None = "none";
    }

    /// <summary>A book series and the position of a book in it ("Mistborn", "2").</summary>
    public class AudiobookSeriesRef
    {
        public string Name { get; set; } = string.Empty;
        /// <summary>As the provider writes it: "2", "2.5", "1-3".</summary>
        public string? Sequence { get; set; }
    }

    /// <summary>One audio file of a book, in playing order.</summary>
    public class AudiobookTrack
    {
        /// <summary>Mongo id of the document in the channel database.</summary>
        public string FileId { get; set; } = string.Empty;
        public int? MessageId { get; set; }
        public bool IsSplit { get; set; }
        public string FileName { get; set; } = string.Empty;
        /// <summary>Extension including the dot.</summary>
        public string Type { get; set; } = string.Empty;
        /// <summary>Folder of the file; disc folders ("CD1") differ from the book folder.</summary>
        public string FolderPath { get; set; } = "/";
        public long Size { get; set; }
        /// <summary>Milliseconds, from Telegram or the file; 0 when unknown.</summary>
        public long DurationMs { get; set; }
        /// <summary>Title Telegram keeps for the audio (the ID3 title).</summary>
        public string? Title { get; set; }
        public bool HasCover { get; set; }
    }

    /// <summary>A chapter, on the timeline of the whole book (all tracks one after the other).</summary>
    public class AudiobookChapter
    {
        public string Title { get; set; } = string.Empty;
        public long StartMs { get; set; }
        public long EndMs { get; set; }
    }

    /// <summary>
    /// An audiobook found in a channel: a folder of audio files (one per chapter,
    /// or several discs) or a single file (an <c>.m4b</c>), identified, when
    /// possible, by a book metadata provider (iTunes, Google Books, Open Library,
    /// Audible).
    /// </summary>
    [BsonIgnoreExtraElements]
    public class Audiobook
    {
        [BsonId]
        public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

        // ----- Where it is -----
        public long ChannelId { get; set; }
        /// <summary>The book folder (or, for a single file book, the folder of the file).</summary>
        public string FolderPath { get; set; } = "/";
        /// <summary>Identifies the group of files across scans: <c>{channel}:{folder}</c> or <c>{channel}:{folder}|{name}</c>.</summary>
        public string GroupKey { get; set; } = string.Empty;
        public List<AudiobookTrack> Tracks { get; set; } = new();
        public long DurationMs { get; set; }
        public long Size { get; set; }
        public DateTime FileDate { get; set; }

        // ----- What the names say -----
        /// <summary>Title read from the folder or file name.</summary>
        public string ParsedTitle { get; set; } = string.Empty;
        public string? ParsedAuthor { get; set; }
        public string? ParsedNarrator { get; set; }
        public string? ParsedSeries { get; set; }
        public string? ParsedSequence { get; set; }
        public int? ParsedYear { get; set; }

        // ----- Identification -----
        /// <summary><c>matched</c>, <c>review</c>, <c>unmatched</c> or <c>ignored</c> (<see cref="LibraryFileStatus"/>).</summary>
        public string Status { get; set; } = LibraryFileStatus.Unmatched;
        public double Confidence { get; set; }
        public string MatchSource { get; set; } = LibraryMatchSource.Auto;
        /// <summary>Identified (or ignored) by hand: rescans never change it.</summary>
        public bool Locked { get; set; }
        /// <summary>Provider that identified the book (<c>itunes</c>, <c>google</c>, <c>openlibrary</c>, <c>audible</c>).</summary>
        public string? Provider { get; set; }
        public string? ProviderId { get; set; }
        /// <summary>Ids elsewhere: <c>asin</c>, <c>isbn</c>, <c>itunes</c>, <c>google</c>, <c>openlibrary</c>.</summary>
        public Dictionary<string, string> ExternalIds { get; set; } = new();
        public string? Error { get; set; }

        // ----- Metadata (provider, else the names) -----
        public string Title { get; set; } = string.Empty;
        public string? Subtitle { get; set; }
        public string SortTitle { get; set; } = string.Empty;
        public List<string> Authors { get; set; } = new();
        public List<string> Narrators { get; set; } = new();
        public List<AudiobookSeriesRef> Series { get; set; } = new();
        public string? Publisher { get; set; }
        public int? Year { get; set; }
        public string? Language { get; set; }
        public List<string> Genres { get; set; } = new();
        public string? Description { get; set; }
        /// <summary>Absolute source URL of the cover at the provider.</summary>
        public string? CoverUrl { get; set; }
        public double? Rating { get; set; }
        /// <summary>Duration of the edition at the provider, to compare with the files.</summary>
        public long? ProviderDurationMs { get; set; }

        // ----- Chapters -----
        public List<AudiobookChapter> Chapters { get; set; } = new();
        public string ChapterSource { get; set; } = Audiobooks.ChapterSource.None;
        /// <summary>The file details (durations, chapters) were read; false: the next scan tries again.</summary>
        public bool DetailsRead { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime ScannedAt { get; set; } = DateTime.UtcNow;
        public DateTime? MetadataFetchedAt { get; set; }

        public string? Asin => ExternalIds.TryGetValue("asin", out var v) ? v : null;
        public string? Isbn => ExternalIds.TryGetValue("isbn", out var v) ? v : null;
        public string? PrimaryAuthor => Authors.FirstOrDefault() ?? ParsedAuthor;
    }

    /// <summary>A position the listener marked, with an optional note.</summary>
    public class AudiobookBookmark
    {
        public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
        public long PositionMs { get; set; }
        public string? Note { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Listening progress of a book, on the timeline of the whole book. Shared by every client.</summary>
    [BsonIgnoreExtraElements]
    public class AudiobookProgress
    {
        /// <summary>The book id.</summary>
        [BsonId]
        public string Id { get; set; } = string.Empty;
        /// <summary>Reserved for per-user state; a single profile for now.</summary>
        public string Profile { get; set; } = "default";
        public long PositionMs { get; set; }
        public long DurationMs { get; set; }
        public bool Finished { get; set; }
        public DateTime? FinishedAt { get; set; }
        /// <summary>The last speed used, so every client starts at it.</summary>
        public double? Speed { get; set; }
        public DateTime StartedAt { get; set; } = DateTime.UtcNow;
        public DateTime LastPlayedAt { get; set; } = DateTime.UtcNow;
        public List<AudiobookBookmark> Bookmarks { get; set; } = new();

        public double Progress => Finished ? 1 : DurationMs > 0 ? Math.Clamp((double)PositionMs / DurationMs, 0, 1) : 0;
    }

    /// <summary>Persisted state of the last (or current) audiobook scan.</summary>
    [BsonIgnoreExtraElements]
    public class AudiobookScanState
    {
        public const string SingletonId = "last";

        [BsonId]
        public string Id { get; set; } = SingletonId;
        public bool Running { get; set; }
        public bool Cancelled { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        /// <summary><c>all</c> or a channel id.</summary>
        public string Scope { get; set; } = "all";
        public bool Force { get; set; }
        public int ChannelsTotal { get; set; }
        public int ChannelsScanned { get; set; }
        public string? CurrentChannel { get; set; }
        public int BooksFound { get; set; }
        /// <summary>Books that have to be identified or read: new, changed, unmatched, or all in a forced scan.</summary>
        public int BooksToProcess { get; set; }
        public int BooksProcessed { get; set; }
        public int BooksNew { get; set; }
        public int BooksRemoved { get; set; }
        public int Matched { get; set; }
        public int Review { get; set; }
        public int Unmatched { get; set; }
        public int Failed { get; set; }
        public string? Error { get; set; }

        public AudiobookScanState Clone() => (AudiobookScanState)MemberwiseClone();
    }
}

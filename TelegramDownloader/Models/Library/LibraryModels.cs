using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TelegramDownloader.Models.Library
{
    public static class LibraryKind
    {
        public const string Movie = "movie";
        public const string Series = "series";
        /// <summary>
        /// Not a kind of item but a section of the catalogue: the movies and
        /// series that are documentaries (see <see cref="LibraryItem.IsDocumentary"/>).
        /// </summary>
        public const string Documentary = "documentary";

        /// <summary>What an item is: a movie or a series.</summary>
        public static bool IsValid(string? kind) => kind == Movie || kind == Series;

        /// <summary>A section of the catalogue: movies, series or documentaries.</summary>
        public static bool IsSection(string? kind) => IsValid(kind) || kind == Documentary;

        /// <summary>
        /// Whether the item is in the section: documentaries are only in theirs,
        /// so movies and series leave them out. Any other value keeps every item.
        /// </summary>
        public static bool InSection(LibraryItem item, string? kind) => kind switch
        {
            Documentary => item.IsDocumentary,
            Movie or Series => item.Kind == kind && !item.IsDocumentary,
            _ => true
        };
    }

    public static class LibraryFileStatus
    {
        /// <summary>Confidently identified.</summary>
        public const string Matched = "matched";
        /// <summary>Identified, but with a score low enough to deserve a human look.</summary>
        public const string Review = "review";
        /// <summary>No candidate reached the minimum score.</summary>
        public const string Unmatched = "unmatched";
        /// <summary>Excluded from the library by the user (trailers, extras...).</summary>
        public const string Ignored = "ignored";
    }

    public static class LibraryMatchSource
    {
        public const string Auto = "auto";
        public const string Manual = "manual";
    }

    /// <summary>A movie or a series identified by a metadata provider.</summary>
    [BsonIgnoreExtraElements]
    public class LibraryItem
    {
        [BsonId]
        public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
        public string Kind { get; set; } = LibraryKind.Movie;
        /// <summary>Provider that identified the item (<c>tmdb</c>, <c>omdb</c>...).</summary>
        public string Provider { get; set; } = string.Empty;
        /// <summary>Id of the item inside <see cref="Provider"/>.</summary>
        public string ProviderId { get; set; } = string.Empty;
        /// <summary>Ids in other databases: <c>tmdb</c>, <c>imdb</c>, <c>tvdb</c>...</summary>
        public Dictionary<string, string> ExternalIds { get; set; } = new();
        public string Title { get; set; } = string.Empty;
        public string? OriginalTitle { get; set; }
        public string SortTitle { get; set; } = string.Empty;
        public int? Year { get; set; }
        public string? Overview { get; set; }
        public string? Tagline { get; set; }
        public string? Status { get; set; }
        public List<string> Genres { get; set; } = new();
        public double? Rating { get; set; }
        public int? VoteCount { get; set; }
        /// <summary>Runtime in minutes (movies) or typical episode runtime (series).</summary>
        public int? Runtime { get; set; }
        /// <summary>Absolute source URL of the poster at the provider.</summary>
        public string? PosterUrl { get; set; }
        public string? BackdropUrl { get; set; }
        public List<LibrarySeason> Seasons { get; set; } = new();
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime MetadataFetchedAt { get; set; } = DateTime.UtcNow;
        /// <summary>Identified by hand: a rescan never reassigns it.</summary>
        public bool Locked { get; set; }
        /// <summary>Files linked to the item (ignored ones excluded). Kept by the scan.</summary>
        public int FileCount { get; set; }
        /// <summary>Series: distinct episodes that have a file.</summary>
        public int EpisodeCount { get; set; }
        /// <summary>Channels the files come from, for the hidden-channel filter.</summary>
        public List<long> ChannelIds { get; set; } = new();
        /// <summary>Some file of the item is in a folder or topic whose rule says "documentaries". Kept by the scan.</summary>
        public bool DocumentaryByRule { get; set; }

        /// <summary>A documentary: so says the genre the provider gave it, or the rule of its folder or topic.</summary>
        [MongoDB.Bson.Serialization.Attributes.BsonIgnore]
        public bool IsDocumentary => DocumentaryByRule || Genres.Any(LibraryGenres.IsDocumentary);

        // ----- Extras (TMDB only): cast and crew, trailers, collection, recommendations, age ratings -----

        /// <summary>Main cast (in billing order) and the directors, writers and creators.</summary>
        public List<LibraryCredit> Credits { get; set; } = new();
        /// <summary>Trailers, teasers and clips, in every language the apps may want.</summary>
        public List<LibraryVideo> Videos { get; set; } = new();
        /// <summary>Movies: the collection (saga) it belongs to.</summary>
        public LibraryCollectionRef? Collection { get; set; }
        /// <summary>TMDB ids of titles of the same kind TMDB recommends.</summary>
        public List<string> Recommendations { get; set; } = new();
        /// <summary>Age rating by country (ISO 3166-1: <c>ES</c>, <c>US</c>...).</summary>
        public Dictionary<string, string> Certifications { get; set; } = new();
        /// <summary>Minimum age set by the administrator; it wins over <see cref="Certifications"/>.</summary>
        public int? AgeOverride { get; set; }
        /// <summary>
        /// Version of the extras stored; items below <see cref="LibraryExtras.Version"/>
        /// get them (again) from TMDB in the background.
        /// </summary>
        public int ExtrasVersion { get; set; }

        public string? ImdbId => ExternalIds.TryGetValue("imdb", out var v) ? v : null;
        public string? TmdbId => ExternalIds.TryGetValue("tmdb", out var v) ? v : Provider == "tmdb" ? ProviderId : null;
    }

    public static class LibraryExtras
    {
        /// <summary>Raise it when the extras gain something, so the items get them again.</summary>
        public const int Version = 1;
        /// <summary>Cast members kept per item.</summary>
        public const int MaxCast = 20;
    }

    public static class LibraryCreditRole
    {
        public const string Actor = "actor";
        public const string Director = "director";
        public const string Writer = "writer";
        /// <summary>Series: who created it.</summary>
        public const string Creator = "creator";
    }

    /// <summary>A person of the cast or the crew of an item.</summary>
    [BsonIgnoreExtraElements]
    public class LibraryCredit
    {
        /// <summary>TMDB person id.</summary>
        public string PersonId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        /// <summary><see cref="LibraryCreditRole"/>.</summary>
        public string Role { get; set; } = LibraryCreditRole.Actor;
        /// <summary>Actors: the character(s) they play.</summary>
        public string? Character { get; set; }
        /// <summary>Crew: the job at TMDB (<c>Screenplay</c>, <c>Novel</c>...).</summary>
        public string? Job { get; set; }
        public string? ProfileUrl { get; set; }
        public int Order { get; set; }
        /// <summary>Series: episodes the actor appears in.</summary>
        public int? EpisodeCount { get; set; }
    }

    /// <summary>A trailer or another video of an item, hosted by YouTube or Vimeo.</summary>
    [BsonIgnoreExtraElements]
    public class LibraryVideo
    {
        public string Key { get; set; } = string.Empty;
        /// <summary><c>YouTube</c> or <c>Vimeo</c>.</summary>
        public string Site { get; set; } = string.Empty;
        public string? Name { get; set; }
        /// <summary><c>Trailer</c>, <c>Teaser</c>, <c>Clip</c>, <c>Featurette</c>...</summary>
        public string Type { get; set; } = string.Empty;
        /// <summary>ISO 639-1 of the audio (<c>es</c>, <c>en</c>...), null when unknown.</summary>
        public string? Language { get; set; }
        /// <summary>ISO 3166-1 of the version (<c>ES</c>, <c>MX</c>...).</summary>
        public string? Country { get; set; }
        public bool Official { get; set; }
        public DateTime? PublishedAt { get; set; }
    }

    /// <summary>The collection (saga) a movie belongs to.</summary>
    [BsonIgnoreExtraElements]
    public class LibraryCollectionRef
    {
        /// <summary>TMDB collection id.</summary>
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? PosterUrl { get; set; }
        public string? BackdropUrl { get; set; }
    }

    /// <summary>A person as TMDB describes them.</summary>
    public class LibraryPersonDetails
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Biography { get; set; }
        public DateTime? Birthday { get; set; }
        public DateTime? Deathday { get; set; }
        public string? PlaceOfBirth { get; set; }
        /// <summary><c>Acting</c>, <c>Directing</c>, <c>Writing</c>...</summary>
        public string? KnownForDepartment { get; set; }
        public string? ProfileUrl { get; set; }
    }

    /// <summary>A collection (saga) as TMDB describes it, with every movie of it.</summary>
    public class LibraryCollectionDetails
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Overview { get; set; }
        public string? PosterUrl { get; set; }
        public string? BackdropUrl { get; set; }
        public List<LibraryCollectionPart> Parts { get; set; } = new();
    }

    public class LibraryCollectionPart
    {
        /// <summary>TMDB movie id.</summary>
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Overview { get; set; }
        public DateTime? ReleaseDate { get; set; }
        public string? PosterUrl { get; set; }
    }

    public class LibrarySeason
    {
        public int Number { get; set; }
        public string? Name { get; set; }
        public string? Overview { get; set; }
        public string? PosterUrl { get; set; }
        public int? EpisodeCount { get; set; }
        public DateTime? AirDate { get; set; }
    }

    [BsonIgnoreExtraElements]
    public class LibraryEpisode
    {
        [BsonId]
        public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
        public string ItemId { get; set; } = string.Empty;
        public int Season { get; set; }
        public int Number { get; set; }
        public string? Title { get; set; }
        public string? Overview { get; set; }
        public string? StillUrl { get; set; }
        public DateTime? AirDate { get; set; }
        public int? Runtime { get; set; }
        public double? Rating { get; set; }
    }

    /// <summary>What the name parser understood from a file name and its folder.</summary>
    [BsonIgnoreExtraElements]
    public class ParsedName
    {
        public string Title { get; set; } = string.Empty;
        public int? Year { get; set; }
        public int? Season { get; set; }
        public int? Episode { get; set; }
        public int? EpisodeEnd { get; set; }
        public bool IsSeries { get; set; }
        /// <summary>Where the title came from: <c>file</c>, <c>folder</c> or <c>caption</c>.</summary>
        public string Source { get; set; } = "file";

        public bool HasTitle => !string.IsNullOrWhiteSpace(Title);
    }

    /// <summary>A video file of a channel index and how it was identified.</summary>
    [BsonIgnoreExtraElements]
    public class LibraryFile
    {
        [BsonId]
        public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
        public long ChannelId { get; set; }
        /// <summary>Mongo id of the document in the channel database.</summary>
        public string FileId { get; set; } = string.Empty;
        public int? MessageId { get; set; }
        public bool IsSplit { get; set; }
        public string FileName { get; set; } = string.Empty;
        /// <summary>Extension including the dot.</summary>
        public string Type { get; set; } = string.Empty;
        public string FolderPath { get; set; } = "/";
        /// <summary>In a group with topics, the topic of the file (1: "General"); null elsewhere.</summary>
        [MongoDB.Bson.Serialization.Attributes.BsonIgnoreIfNull]
        public int? TopicId { get; set; }
        public long Size { get; set; }
        public DateTime FileDate { get; set; }
        public ParsedName Parsed { get; set; } = new();
        public string Status { get; set; } = LibraryFileStatus.Unmatched;
        public string? ItemId { get; set; }
        public string? Kind { get; set; }
        public int? Season { get; set; }
        public int? Episode { get; set; }
        public double Confidence { get; set; }
        public string MatchSource { get; set; } = LibraryMatchSource.Auto;
        /// <summary>Set by a manual action: rescans leave it alone.</summary>
        public bool Locked { get; set; }
        /// <summary>Folder rule or folder-name hint applied at scan time; a change triggers a rescan.</summary>
        public string? RuleKind { get; set; }
        /// <summary>Title assigned to the folder at scan time (<c>tmdb:1396</c>); a change triggers a rescan.</summary>
        public string? RuleTitle { get; set; }
        public DateTime ScannedAt { get; set; } = DateTime.UtcNow;
        public string? Error { get; set; }

        public static string KeyOf(long channelId, string fileId) => $"{channelId}:{fileId}";
        public string Key => KeyOf(ChannelId, FileId);
    }

    /// <summary>Playback progress of one file. One document per file, shared by every client.</summary>
    [BsonIgnoreExtraElements]
    public class WatchState
    {
        [BsonId]
        public string Id { get; set; } = string.Empty;   // see IdOf
        public long ChannelId { get; set; }
        public string FileId { get; set; } = string.Empty;
        public string? FileName { get; set; }
        public string? ItemId { get; set; }
        public int? Season { get; set; }
        public int? Episode { get; set; }
        /// <summary>The user it belongs to (its id; <c>default</c> is the administrator).</summary>
        public string Profile { get; set; } = "default";

        /// <summary>
        /// "{channelId}:{fileId}" for the administrator (as before there were
        /// users), "{profile}/{channelId}:{fileId}" for anyone else.
        /// </summary>
        public static string IdOf(string profile, long channelId, string fileId) =>
            profile == "default" ? LibraryFile.KeyOf(channelId, fileId) : $"{profile}/{LibraryFile.KeyOf(channelId, fileId)}";
        public long PositionMs { get; set; }
        public long DurationMs { get; set; }
        public bool Completed { get; set; }
        public int PlayCount { get; set; }
        public DateTime FirstPlayedAt { get; set; } = DateTime.UtcNow;
        public DateTime LastPlayedAt { get; set; } = DateTime.UtcNow;

        public double Progress => DurationMs > 0 ? Math.Clamp((double)PositionMs / DurationMs, 0, 1) : 0;
        public bool InProgress => !Completed && PositionMs > 0;
    }

    /// <summary>A channel folder a scan is limited to, with its subfolders.</summary>
    [BsonIgnoreExtraElements]
    public class LibraryScanFolder
    {
        public long ChannelId { get; set; }
        public string Path { get; set; } = "/";
    }

    /// <summary>Persisted state of the last (or current) library scan.</summary>
    [BsonIgnoreExtraElements]
    public class LibraryScanState
    {
        public const string SingletonId = "last";

        [BsonId]
        public string Id { get; set; } = SingletonId;
        public bool Running { get; set; }
        public bool Cancelled { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        /// <summary><c>all</c>, a channel id, or <c>folders</c> when <see cref="Folders"/> belong to several channels.</summary>
        public string Scope { get; set; } = "all";
        /// <summary>Only the files of these folders (and their subfolders). Null: no limit.</summary>
        public List<LibraryScanFolder>? Folders { get; set; }
        public bool Force { get; set; }
        public int ChannelsTotal { get; set; }
        public int ChannelsScanned { get; set; }
        public string? CurrentChannel { get; set; }
        public int FilesSeen { get; set; }
        /// <summary>Files that have to be identified: new ones, unmatched ones, or all in a forced scan.</summary>
        public int FilesToProcess { get; set; }
        /// <summary>How many of <see cref="FilesToProcess"/> are done.</summary>
        public int FilesProcessed { get; set; }
        public int FilesNew { get; set; }
        public int FilesRemoved { get; set; }
        public int Matched { get; set; }
        public int Review { get; set; }
        public int Unmatched { get; set; }
        public int Failed { get; set; }
        public string? Error { get; set; }

        public LibraryScanState Clone() => (LibraryScanState)MemberwiseClone();
    }

    /// <summary>Cached provider response so rescans don't repeat the same search.</summary>
    [BsonIgnoreExtraElements]
    public class ProviderCacheEntry
    {
        [BsonId]
        public string Id { get; set; } = string.Empty;
        public string Json { get; set; } = string.Empty;
        public DateTime ExpiresAt { get; set; }
    }
}

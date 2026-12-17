

using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson;
using TelegramDownloader.Data.db;
using Newtonsoft.Json;
using TelegramDownloader.Data;
using System.Diagnostics;
using TelegramDownloader.Services;

namespace TelegramDownloader.Models
{
    /// <summary>
    /// How exported STRM files (Emby/Kodi/etc.) play media from Telegram.
    /// </summary>
    public enum StreamingMode
    {
        /// <summary>
        /// Stream chunks directly from Telegram on demand. Playback starts immediately,
        /// nothing is stored on disk, but every play re-downloads from Telegram.
        /// </summary>
        DirectStream = 0,
        /// <summary>
        /// Stream immediately while a background download fills the local cache.
        /// Playback starts from second one and subsequent plays are served from disk.
        /// </summary>
        ProgressiveCache = 1,
        /// <summary>
        /// Download the whole file to the local cache before playback starts (legacy behavior).
        /// </summary>
        Preload = 2
    }

    public class GeneralConfigStatic
    {
        public static GeneralConfig config { get; set; } = new GeneralConfig();
        public static TLConfig tlconfig { get; set; } = new TLConfig();

        public static async Task SaveChanges(IDbService db, GeneralConfig gc)
        {
            // Validate MemorySplitSizeGB <= SplitSize
            if (gc.EnableMemorySplitUpload && gc.SplitSize > 0 && gc.MemorySplitSizeGB > gc.SplitSize)
            {
                gc.MemorySplitSizeGB = gc.SplitSize;
            }

            // Ensure MemorySplitSizeGB is within valid range based on Telegram limits
            // Premium: max 4, Non-premium: max 2 (same as Telegram file size limits)
            int maxAllowedSize = TelegramService.isPremium ? 4 : 2;
            if (gc.MemorySplitSizeGB < 1) gc.MemorySplitSizeGB = 1;
            if (gc.MemorySplitSizeGB > maxAllowedSize) gc.MemorySplitSizeGB = maxAllowedSize;

            // Keep the legacy flag in sync so older builds reading this config behave the same
            if (gc.StrmStreamingMode.HasValue)
                gc.PreloadFilesOnStream = gc.StrmStreamingMode.Value == StreamingMode.Preload;

            await db.SaveConfig(gc);
            config = gc;
            if (gc.SplitSize > 0)
            {
                TelegramService.SetSplitSizeGB();
            }


        }

        public static void AddFavouriteChannel(long id)
        {
            config.FavouriteChannels.Add(id);
        }

        public static void DeleteFavouriteChannel(long id)
        {
            config.FavouriteChannels.Remove(id);
        }

        public static void AddHiddenChannel(long id)
        {
            config.HiddenChannels.Add(id);
        }

        public static void DeleteHiddenChannel(long id)
        {
            config.HiddenChannels.Remove(id);
        }

        public static void loadDbConfig()
        {
            tlconfig = LoadJson<TLConfig>("./Configuration/config.json");
        } 

        public static async Task<GeneralConfig> Load(IDbService db)
        {
            config = await db.LoadConfig();
            return config;
        }

        public static T LoadJson<T>(string file)
        {
            if (File.Exists(file))
                using (StreamReader r = new StreamReader(file))
                {
                    string json = r.ReadToEnd();
                    T item = JsonConvert.DeserializeObject<T>(json);
                    return item;
                }
            return default(T);
        }

    }

    [BsonIgnoreExtraElements]
    public class GeneralConfig
    {
        [BsonId]
        public string type = "general";
        public bool ShouldNotify { get; set; } = false;
        public int TimeSleepBetweenTransactions { get; set; } = 2000;
        public int SplitSize { get; set; } = 0;
        public int MaxSimultaneousDownloads = 1;
        public bool CheckHash { get; set; } = false;
        /// <summary>
        /// Maximum image upload size in megabytes. if 0, All images will be sent as a file
        /// </summary>
        public int MaxImageUploadSizeInMb { get; set; } = 10;
        /// <summary>
        /// downloads the entire file when it weighs less than indicated
        /// </summary>
        public int MaxPreloadFileSizeInMb { get; set; } = 30;
        public bool ShouldShowCaptionPath { get; set; } = false;
        public bool ShouldShowLogInTerminal { get; set; } = false;
        public bool PreloadFilesOnStream { get; set; } = false;
        /// <summary>
        /// Streaming mode used by exported STRM files. Null means "not set yet":
        /// the effective mode is then derived from the legacy PreloadFilesOnStream flag.
        /// </summary>
        [BsonRepresentation(BsonType.String)]
        public StreamingMode? StrmStreamingMode { get; set; } = null;

        public StreamingMode GetEffectiveStreamingMode()
        {
            if (StrmStreamingMode.HasValue)
                return StrmStreamingMode.Value;
            return PreloadFilesOnStream ? StreamingMode.Preload : StreamingMode.DirectStream;
        }
        public bool ShouldShowPaginatedFileChannel { get; set; } = false;
        public bool hasFileManagerVirtualScroll { get; set; } = false;
        public bool UseMobileFileManagerAlways { get; set; } = false;
        public bool ShowChannelImages { get; set; } = false;
        /// <summary>When true, channels marked as hidden are still shown in the
        /// channel lists (web + API); when false they are excluded.</summary>
        public bool ShowHiddenChannels { get; set; } = false;
        public List<long> FavouriteChannels { get; set; } = new List<long>();
        /// <summary>Ids of channels the user chose to hide from the channel lists.</summary>
        public List<long> HiddenChannels { get; set; } = new List<long>();

        // API / WebDAV credentials, managed from the Config page and persisted in
        // MongoDB. When set here they take precedence over the equivalents in
        // config.json (TLConfig), so they can be changed from the UI without
        // editing files or restarting. Empty => fall back to config.json.
        public string? MobileApiKey { get; set; }
        public string? WebDavUser { get; set; }
        public string? WebDavPassword { get; set; }

        // Task Persistence Settings
        public bool EnableTaskPersistence { get; set; } = true;
        public int TaskPersistenceDebounceSeconds { get; set; } = 5;
        public int StaleTaskCleanupDays { get; set; } = 7;
        public bool AutoResumeOnStartup { get; set; } = true;

        // Video Transcoding Settings
        /// <summary>
        /// Enable FFmpeg video transcoding for non-browser formats (MKV, AVI, WMV, etc.)
        /// Requires FFmpeg to be installed on the system
        /// </summary>
        public bool EnableVideoTranscoding { get; set; } = false;

        // Refresh Data Settings
        /// <summary>
        /// Enable refresh data option for channels where you are admin/owner.
        /// By default, refresh is only available for channels you don't own.
        /// </summary>
        public bool EnableRefreshOwnChannels { get; set; } = false;
        /// <summary>
        /// Index refresh: search one media type after another instead of all of
        /// them at once (fewer requests per second, fewer FLOOD_WAIT).
        /// </summary>
        public bool RefreshOneTypeAtATime { get; set; } = false;

        // Memory Split Upload Settings
        /// <summary>
        /// Enable memory-based file splitting for large file uploads.
        /// When enabled, files larger than MemorySplitSizeGB will be read and uploaded in chunks
        /// without creating temporary split files on disk.
        /// </summary>
        public bool EnableMemorySplitUpload { get; set; } = false;

        /// <summary>
        /// Size in GB for each memory chunk when uploading large files.
        /// Premium accounts: 1-4 GB, Non-premium: 1-2 GB.
        /// Only used when EnableMemorySplitUpload is true.
        /// Note: Uses Telegram's actual size limits (1GB = 1024*1024*1000 bytes, not 1024^3).
        /// </summary>
        public int MemorySplitSizeGB { get; set; } = 2;

        // Transfer Speed Settings
        /// <summary>
        /// Number of 512KB file chunks requested in parallel per transfer (1-16).
        /// WTelegramClient's default of 2 caps throughput at roughly 1MB per
        /// round-trip to Telegram's data center (~5-7 MB/s on typical latency).
        /// Higher values remove that latency bottleneck; the server-side speed
        /// limit for non-Premium accounts still applies. Takes effect on the
        /// next transfer, no restart needed.
        /// </summary>
        public int ParallelTransfers { get; set; } = 4;

        // Multi-connection download settings
        /// <summary>
        /// EXPERIMENTAL: download large files using several parallel MTProto
        /// connections, the same technique Telegram Desktop uses to reach high
        /// speeds. Telegram limits throughput per connection (~5-6 MB/s), so a
        /// single connection cannot go faster no matter how many chunks are in
        /// flight; multiple connections each get their own allowance. The extra
        /// connections are clones of the main session (same authorization, own
        /// connection), so no new device entries are created on the account.
        /// </summary>
        public bool EnableMultiConnectionDownloads { get; set; } = false;

        /// <summary>
        /// Number of parallel connections used per file download (2-8).
        /// Only used when EnableMultiConnectionDownloads is true.
        /// App default: 4. Recommended: 4-8.
        /// </summary>
        public int DownloadConnections { get; set; } = 4;

        /// <summary>
        /// Size in KB of each file chunk requested (upload.getFile limit).
        /// Telegram only allows 128, 256, 512 or 1024 (values are snapped to
        /// the nearest allowed one). WTelegramClient's own default is 512;
        /// app default is 1024 (fewer round-trips).
        /// Only used when EnableMultiConnectionDownloads is true.
        /// </summary>
        public int MultiConnectionPartSizeKB { get; set; } = 1024;

        /// <summary>
        /// Size in MB (1-16) of the work unit assigned to each connection.
        /// All parts of a block are requested in parallel on the same
        /// connection, so BlockSize / PartSize = requests in flight per
        /// connection. App default: 4 (= 4 x 1MB in flight).
        /// Only used when EnableMultiConnectionDownloads is true.
        /// </summary>
        public int MultiConnectionBlockSizeMB { get; set; } = 4;

        /// <summary>
        /// Files smaller than this size in MB use the normal single-connection
        /// download (the setup cost is not worth it for small files).
        /// App default: 32.
        /// Only used when EnableMultiConnectionDownloads is true.
        /// </summary>
        public int MultiConnectionMinFileSizeMB { get; set; } = 32;

        /// <summary>
        /// EXPERIMENTAL: send large files through several parallel connections
        /// (the parts are spread over the same pool of cloned sessions as the
        /// multi-connection downloads). Uses MultiConnectionMinFileSizeMB and,
        /// per connection, ParallelTransfers parts in flight.
        /// </summary>
        public bool EnableMultiConnectionUploads { get; set; } = false;

        /// <summary>
        /// Number of parallel connections used per file upload (2-8).
        /// Only used when EnableMultiConnectionUploads is true.
        /// </summary>
        public int UploadConnections { get; set; } = 4;

        /// <summary>
        /// Keep a copy on disk of the audio and video played in the web player
        /// (the progressive cache, and the full copy FFmpeg reads to transcode).
        /// Off: they are streamed from Telegram through memory and nothing is
        /// written to disk; every play downloads them again. Files already
        /// complete in the cache are still served from it. Default: on.
        /// </summary>
        public bool PlaybackDiskCache { get; set; } = true;

        /// <summary>
        /// How the web player gets audio and video: <c>disk</c> (copy in the
        /// disk cache), <c>direct</c> (straight from Telegram, nothing kept) or
        /// <c>buffer</c> (a memory buffer of PlaybackBufferSeconds ahead per
        /// playback, freed as it plays, within PlaybackBufferMaxMB for all of
        /// them). Null: from PlaybackDiskCache (disk or direct).
        /// </summary>
        public string PlaybackMode { get; set; }

        /// <summary>
        /// Same choices for audio: <c>disk</c>, <c>direct</c> or <c>buffer</c>;
        /// <c>same</c> or null plays it like the video (PlaybackMode).
        /// </summary>
        public string AudioPlaybackMode { get; set; }

        /// <summary>Seconds of media the memory buffer keeps ahead of the player (10-900).</summary>
        public int PlaybackBufferSeconds { get; set; } = 120;

        /// <summary>
        /// Once the memory buffer is full, it downloads again when less than this
        /// percentage of it is left ahead, in one block (10-100; 100 tops it up all the time).
        /// </summary>
        public int PlaybackBufferRefillPercent { get; set; } = 50;

        /// <summary>Memory, in MB, all the playback buffers may use together (16-4096).</summary>
        public int PlaybackBufferMaxMB { get; set; } = 256;

        // Media library (movies / series identified from the channel indexes)
        /// <summary>Master switch of the media library. Off: no scans, library endpoints answer 503.</summary>
        public bool LibraryEnabled { get; set; } = false;
        /// <summary>Language for titles and overviews at providers that support it (TMDB), e.g. es-ES.</summary>
        public string LibraryLanguage { get; set; } = "es-ES";
        /// <summary>Scan a channel's new files right after its index is refreshed.</summary>
        public bool LibraryAutoScan { get; set; } = true;
        /// <summary>Channels the library scans. Empty means every channel with an index.</summary>
        public List<long> LibraryIncludedChannels { get; set; } = new List<long>();
        /// <summary>Channels the library never scans, even when included.</summary>
        public List<long> LibraryExcludedChannels { get; set; } = new List<long>();
        /// <summary>
        /// Groups with topics of which the library only scans some topics. A
        /// group that is not listed, or listed without topics, is scanned whole.
        /// </summary>
        public List<LibraryChannelTopics> LibraryChannelTopics { get; set; } = new List<LibraryChannelTopics>();
        /// <summary>Fraction of the duration after which a file counts as watched (0.5-1).</summary>
        public double LibraryWatchedThreshold { get; set; } = 0.92;
        /// <summary>Metadata providers, their keys and the order they are asked in.</summary>
        public List<LibraryProviderConfig> LibraryProviders { get; set; } = new List<LibraryProviderConfig>();
        /// <summary>What a channel folder holds (movies, series, nothing). Longest matching path wins.</summary>
        public List<LibraryFolderRule> LibraryFolderRules { get; set; } = new List<LibraryFolderRule>();
        /// <summary>Built-in name cleanup rules turned on (<see cref="Services.Library.NameCleaner.Presets"/>). Null: the default ones.</summary>
        public List<string>? LibraryCleanupPresets { get; set; }
        /// <summary>The user's own name cleanup rules, applied in order after the built-in ones.</summary>
        public List<LibraryCleanupRule> LibraryCleanupRules { get; set; } = new List<LibraryCleanupRule>();

        // Audiobooks (identified from the audio files of the same channels as the library)
        /// <summary>Master switch of the audiobooks. Off: no scans, the catalogue endpoints answer 503.</summary>
        public bool AudiobooksEnabled { get; set; } = false;
        /// <summary>Scan a channel's new audio files right after its index is refreshed.</summary>
        public bool AudiobookAutoScan { get; set; } = true;
        /// <summary>Language of the books looked for (ISO 639-1, <c>es</c>): picks the iTunes store and filters Google Books.</summary>
        public string AudiobookLanguage { get; set; } = "es";
        /// <summary>Audible store asked: es, us, uk, de, fr, it, ca, au, jp, in.</summary>
        public string AudibleRegion { get; set; } = "es";
        /// <summary>Book metadata providers, their keys and the order they are preferred in.</summary>
        public List<LibraryProviderConfig> AudiobookProviders { get; set; } = new List<LibraryProviderConfig>();

    }

    /// <summary>A folder of a channel index and the kind of content the library should expect there.</summary>
    [BsonIgnoreExtraElements]
    /// <summary>The topics of a group with topics the library scans.</summary>
    public class LibraryChannelTopics
    {
        public long ChannelId { get; set; }
        /// <summary>Topic ids (1: "General"). Empty: every topic.</summary>
        public List<int> Topics { get; set; } = new List<int>();
    }

    public class LibraryFolderRule
    {
        public long ChannelId { get; set; }
        /// <summary>Folder path as stored in the index (<c>/Series/</c>); <c>/</c> is the whole channel.</summary>
        public string Path { get; set; } = "/";
        /// <summary>
        /// In a group with topics, the topic the rule is for (1: "General"): it
        /// decides every file of the topic, whatever its folder, and wins over
        /// the folder rules. Its <see cref="Path"/> is always <c>/</c>.
        /// </summary>
        public int? TopicId { get; set; }
        /// <summary><c>movie</c>, <c>series</c>, <c>audiobook</c> or <c>ignore</c>.</summary>
        public string Kind { get; set; } = "series";
        /// <summary>Series: the title every file of the folder belongs to, at <see cref="Provider"/>. Empty: each file is looked up.</summary>
        public string? ProviderId { get; set; }
        public string? Provider { get; set; }
        /// <summary>Name and year of that title, to show the rule.</summary>
        public string? Title { get; set; }
        public int? Year { get; set; }

        /// <summary>Identifies the assigned title, null when the rule has none.</summary>
        [BsonIgnore]
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public string? TitleKey => Kind == Library.LibraryKind.Series && !string.IsNullOrWhiteSpace(Provider) && !string.IsNullOrWhiteSpace(ProviderId)
            ? $"{Provider.ToLowerInvariant()}:{ProviderId}"
            : null;
    }

    /// <summary>
    /// A regular expression the library applies to file and folder names
    /// before looking for the title: <c>remove</c> replaces what matches,
    /// <c>cut</c> drops it and everything after it (keeping the year and the
    /// episode number).
    /// </summary>
    [BsonIgnoreExtraElements]
    public class LibraryCleanupRule
    {
        public string Pattern { get; set; } = string.Empty;
        /// <summary><c>remove</c> or <c>cut</c>.</summary>
        public string Mode { get; set; } = "remove";
        /// <summary>What <c>remove</c> puts instead of the match; empty deletes it.</summary>
        public string? Replacement { get; set; }
        public bool Enabled { get; set; } = true;
    }

    /// <summary>One metadata provider of the media library (tmdb, omdb...).</summary>
    [BsonIgnoreExtraElements]
    public class LibraryProviderConfig
    {
        public string Id { get; set; } = string.Empty;
        public bool Enabled { get; set; }
        public string? ApiKey { get; set; }
        /// <summary>Lower goes first when identifying.</summary>
        public int Priority { get; set; } = 100;
    }

    public class TLConfig
    {
        public string? api_id { get; set; }
        public string? hash_id { get; set;}
        public string? mongo_connection_string { get; set; }
        public bool? avoid_checking_certificate { get; set; }
        public bool? open_browser_on_startup { get; set; }
        /// <summary>
        /// API key for mobile app authentication. If set, mobile API endpoints require this key in X-Api-Key header.
        /// </summary>
        public string? mobile_api_key { get; set; }

        /// <summary>
        /// Username for the native WebDAV endpoint (HTTP Basic). If empty, the
        /// WebDAV endpoint is open (development mode). Used by Hyper Backup and
        /// other WebDAV clients that authenticate with user/password.
        /// </summary>
        public string? webdav_user { get; set; }

        /// <summary>
        /// Password for the native WebDAV endpoint (HTTP Basic). Only checked
        /// when <see cref="webdav_user"/> is set. Serve over HTTPS: Basic auth
        /// sends credentials base64-encoded.
        /// </summary>
        public string? webdav_password { get; set; }

        /// <summary>
        /// Reverse proxies allowed to set X-Forwarded-For/Proto/Host (IPs or
        /// CIDR ranges). Overridden by the <c>TrustedProxies</c> setting
        /// (appsettings or environment variable). Default when both are empty:
        /// loopback and private ranges.
        /// </summary>
        public List<string>? trusted_proxies { get; set; }
    }
}

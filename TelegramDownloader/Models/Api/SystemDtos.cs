using TelegramDownloader.Services;

namespace TelegramDownloader.Models.Api
{
    /// <summary>Server identity and health, returned by <c>GET /api/v1/system/info</c>.</summary>
    public class ServerInfoDto
    {
        public string Product { get; set; } = "TelegramFileManager";
        public string Version { get; set; } = string.Empty;

        /// <summary>Highest API version this server implements.</summary>
        public string ApiVersion { get; set; } = "1.0";

        public DateTime ServerTimeUtc { get; set; } = DateTime.UtcNow;
        public bool MongoConnected { get; set; }
        public bool TelegramConfigured { get; set; }
        public bool TelegramAuthenticated { get; set; }
        public bool SetupComplete { get; set; }

        /// <summary>Relative path of the SignalR hub streaming transfer updates.</summary>
        public string TransfersHubPath { get; set; } = "/hubs/transfers";

        /// <summary>Relative path of the SignalR hub streaming application events (notifications, progress, session state).</summary>
        public string EventsHubPath { get; set; } = "/hubs/events";

        /// <summary>True when the server requires an <c>X-Api-Key</c> header.</summary>
        public bool RequiresApiKey { get; set; }
    }

    /// <summary>Machine resource usage, returned by <c>GET /api/v1/system/metrics</c>.</summary>
    public class SystemMetricsDto
    {
        public double SystemCpuUsage { get; set; }
        public double AppCpuUsage { get; set; }
        public int ProcessorCount { get; set; }

        public long TotalMemoryBytes { get; set; }
        public long UsedMemoryBytes { get; set; }
        public long AvailableMemoryBytes { get; set; }
        public double MemoryUsagePercent { get; set; }
        public long AppMemoryBytes { get; set; }

        public string? TempFolderPath { get; set; }
        public long TempFolderSizeBytes { get; set; }
        public long DiskTotalBytes { get; set; }
        public long DiskUsedBytes { get; set; }
        public long DiskFreeBytes { get; set; }
        public double DiskUsagePercent { get; set; }

        public static SystemMetricsDto From(SystemMetrics m) => new()
        {
            SystemCpuUsage = m.SystemCpuUsage,
            AppCpuUsage = m.AppCpuUsage,
            ProcessorCount = m.ProcessorCount,
            TotalMemoryBytes = m.TotalMemoryBytes,
            UsedMemoryBytes = m.UsedMemoryBytes,
            AvailableMemoryBytes = m.AvailableMemoryBytes,
            MemoryUsagePercent = m.MemoryUsagePercent,
            AppMemoryBytes = m.AppMemoryBytes,
            TempFolderPath = m.TempFolderPath,
            TempFolderSizeBytes = m.TempFolderSizeBytes,
            DiskTotalBytes = m.DiskTotalBytes,
            DiskUsedBytes = m.DiskUsedBytes,
            DiskFreeBytes = m.DiskFreeBytes,
            DiskUsagePercent = m.DiskUsagePercent
        };
    }

    /// <summary>Progress of the first-run wizard.</summary>
    public class SetupStatusDto
    {
        /// <summary><c>Complete</c>, <c>MongoDbRequired</c> or <c>TelegramRequired</c>.</summary>
        public string CurrentStep { get; set; } = string.Empty;
        public bool MongoDbConfigured { get; set; }
        public bool MongoDbConnected { get; set; }
        public bool TelegramConfigured { get; set; }
        public string? MongoDbError { get; set; }
    }

    /// <summary>Statistics of one indexed channel database.</summary>
    public class DatabaseStatsDto
    {
        public string ChannelId { get; set; } = string.Empty;
        public string? ChannelName { get; set; }
        public long SizeInBytes { get; set; }
        public string SizeText { get; set; } = "0 B";
        public long DocumentCount { get; set; }
        public DateTime? CreatedAt { get; set; }
        public DateTime? LastModified { get; set; }
    }

    /// <summary>Result of a filter-path integrity analysis on a channel database.</summary>
    public class PathAnalysisDto
    {
        public string DatabaseName { get; set; } = string.Empty;
        public int TotalItems { get; set; }
        public int ItemsWithIssues { get; set; }
        public int FilterPathIssues { get; set; }
        public int FilterIdIssues { get; set; }
        public int FilePathIssues { get; set; }
        public bool HasIssues { get; set; }
        public string? Error { get; set; }
    }

    /// <summary>Application configuration exposed for reading and updating.</summary>
    public class AppConfigDto
    {
        public bool ShouldNotify { get; set; }
        public int TimeSleepBetweenTransactions { get; set; }
        public int SplitSize { get; set; }
        public int MaxSimultaneousDownloads { get; set; }
        public bool CheckHash { get; set; }
        public int MaxImageUploadSizeInMb { get; set; }
        public int MaxPreloadFileSizeInMb { get; set; }
        public bool ShouldShowCaptionPath { get; set; }
        public bool ShouldShowLogInTerminal { get; set; }

        /// <summary><c>DirectStream</c>, <c>ProgressiveCache</c> or <c>Preload</c>.</summary>
        public string StrmStreamingMode { get; set; } = nameof(StreamingMode.DirectStream);

        public bool ShouldShowPaginatedFileChannel { get; set; }
        public bool ShowChannelImages { get; set; }
        public bool ShowHiddenChannels { get; set; }
        public List<long> FavouriteChannels { get; set; } = new();
        public List<long> HiddenChannels { get; set; } = new();

        public bool EnableTaskPersistence { get; set; }
        public int TaskPersistenceDebounceSeconds { get; set; }
        public int StaleTaskCleanupDays { get; set; }
        public bool AutoResumeOnStartup { get; set; }

        public bool EnableVideoTranscoding { get; set; }
        public bool EnableRefreshOwnChannels { get; set; }

        /// <summary>Index refreshes search one media type after another instead of all at once.</summary>
        public bool RefreshOneTypeAtATime { get; set; }

        public bool EnableMemorySplitUpload { get; set; }
        public int MemorySplitSizeGB { get; set; }
        public int ParallelTransfers { get; set; }

        public bool EnableMultiConnectionDownloads { get; set; }
        public int DownloadConnections { get; set; }
        public int MultiConnectionPartSizeKB { get; set; }
        public int MultiConnectionBlockSizeMB { get; set; }
        public int MultiConnectionMinFileSizeMB { get; set; }
        public bool EnableMultiConnectionUploads { get; set; }
        public int UploadConnections { get; set; }
        /// <summary>Keep a disk copy of the audio and video played (off: streamed through memory only).</summary>
        public bool PlaybackDiskCache { get; set; }
        /// <summary><c>disk</c>, <c>direct</c> or <c>buffer</c> (memory buffer ahead of the player).</summary>
        public string PlaybackMode { get; set; } = "disk";
        /// <summary>Audio: <c>same</c> (like the video), <c>disk</c>, <c>direct</c> or <c>buffer</c>.</summary>
        public string AudioPlaybackMode { get; set; } = "same";
        public int PlaybackBufferSeconds { get; set; }
        /// <summary>Once full, the buffer downloads again under this percentage of it (10-100).</summary>
        public int PlaybackBufferRefillPercent { get; set; }
        public int PlaybackBufferMaxMB { get; set; }

        /// <summary>Always use the touch file manager in the web UI, also on desktop.</summary>
        public bool UseMobileFileManagerAlways { get; set; }

        /// <summary>Virtual scrolling in the web UI file manager.</summary>
        public bool HasFileManagerVirtualScroll { get; set; }

        /// <summary>
        /// Always <c>app</c>: the server root redirects to the web app at
        /// <c>/app/</c>. Kept for older clients; the classic interface was removed.
        /// </summary>
        public string DefaultWebUi { get; set; } = "app";

        /// <summary>
        /// API key for apps, masked (<c>****</c> plus the last 4 characters);
        /// null when none is set. Set it with <c>mobileApiKey</c> in the PATCH body.
        /// </summary>
        public string? MobileApiKey { get; set; }

        /// <summary>An API key is configured (here or in config.json).</summary>
        public bool MobileApiKeySet { get; set; }

        /// <summary>WebDAV user name.</summary>
        public string? WebDavUser { get; set; }

        /// <summary>A WebDAV password is configured. The password itself is never returned.</summary>
        public bool WebDavPasswordSet { get; set; }

        public bool LibraryEnabled { get; set; }
        public string LibraryLanguage { get; set; } = "es-ES";
        public bool LibraryAutoScan { get; set; }
        /// <summary>Channels to scan; empty means every indexed channel.</summary>
        public List<long> LibraryIncludedChannels { get; set; } = new();
        public List<long> LibraryExcludedChannels { get; set; } = new();
        /// <summary>Groups with topics of which only some topics are scanned (<c>channelId</c>, <c>topics</c>). Not listed: the whole group.</summary>
        public List<LibraryChannelTopics> LibraryChannelTopics { get; set; } = new();
        public double LibraryWatchedThreshold { get; set; }
        /// <summary>Metadata providers with masked keys. Update them with <c>libraryProviders</c> in the PATCH body.</summary>
        public List<ApiLibraryProviderDto> LibraryProviders { get; set; } = new();
        /// <summary>What each channel folder holds: <c>movie</c>, <c>series</c>, <c>audiobook</c> or <c>ignore</c>. Longest path wins.</summary>
        public List<LibraryFolderRule> LibraryFolderRules { get; set; } = new();
        /// <summary>Built-in name cleanup rules turned on: websites, channel-prefix, mentions, leading-number, cut-parenthesis, cut-bracket, cut-dash, glued-quality, parentheses, brackets.</summary>
        public List<string> LibraryCleanupPresets { get; set; } = new();
        /// <summary>The user's own name cleanup rules (<c>pattern</c>, <c>mode</c> remove|cut, <c>replacement</c>, <c>enabled</c>), applied in order after the built-in ones.</summary>
        public List<LibraryCleanupRule> LibraryCleanupRules { get; set; } = new();

        public bool AudiobooksEnabled { get; set; }
        public bool AudiobookAutoScan { get; set; }
        /// <summary>ISO 639-1 language of the books looked for (<c>es</c>).</summary>
        public string AudiobookLanguage { get; set; } = "es";
        /// <summary>Audible store: es, us, uk, de, fr, it, ca, au, jp, in.</summary>
        public string AudibleRegion { get; set; } = "es";
        /// <summary>Book providers with masked keys, in priority order. Update them with <c>audiobookProviders</c> in the PATCH body.</summary>
        public List<ApiBookProviderDto> AudiobookProviders { get; set; } = new();

        public static AppConfigDto From(GeneralConfig c) => new()
        {
            AudiobooksEnabled = c.AudiobooksEnabled,
            AudiobookAutoScan = c.AudiobookAutoScan,
            AudiobookLanguage = string.IsNullOrWhiteSpace(c.AudiobookLanguage) ? "es" : c.AudiobookLanguage,
            AudibleRegion = Services.Audiobooks.AudibleProvider.NormalizeRegion(c.AudibleRegion),
            AudiobookProviders = Services.Audiobooks.BookProviderRegistry.EffectiveConfigs(c).Select(Controllers.Api.V1.AudiobooksController.ProviderDto).ToList(),
            LibraryEnabled = c.LibraryEnabled,
            LibraryLanguage = c.LibraryLanguage ?? "es-ES",
            LibraryAutoScan = c.LibraryAutoScan,
            LibraryIncludedChannels = c.LibraryIncludedChannels ?? new List<long>(),
            LibraryExcludedChannels = c.LibraryExcludedChannels ?? new List<long>(),
            LibraryChannelTopics = c.LibraryChannelTopics ?? new List<LibraryChannelTopics>(),
            LibraryWatchedThreshold = c.LibraryWatchedThreshold,
            LibraryProviders = Services.Library.MetadataProviderRegistry.EffectiveConfigs(c)
                .Select(p => ApiLibraryProviderDto.From(Services.Library.MetadataProviderRegistry.Describe(p.Id)!, p)).ToList(),
            LibraryFolderRules = c.LibraryFolderRules ?? new List<LibraryFolderRule>(),
            LibraryCleanupPresets = (c.LibraryCleanupPresets ?? Services.Library.NameCleaner.DefaultPresets).ToList(),
            LibraryCleanupRules = c.LibraryCleanupRules ?? new List<LibraryCleanupRule>(),
            ShouldNotify = c.ShouldNotify,
            TimeSleepBetweenTransactions = c.TimeSleepBetweenTransactions,
            SplitSize = c.SplitSize,
            MaxSimultaneousDownloads = c.MaxSimultaneousDownloads,
            CheckHash = c.CheckHash,
            MaxImageUploadSizeInMb = c.MaxImageUploadSizeInMb,
            MaxPreloadFileSizeInMb = c.MaxPreloadFileSizeInMb,
            ShouldShowCaptionPath = c.ShouldShowCaptionPath,
            ShouldShowLogInTerminal = c.ShouldShowLogInTerminal,
            StrmStreamingMode = c.GetEffectiveStreamingMode().ToString(),
            ShouldShowPaginatedFileChannel = c.ShouldShowPaginatedFileChannel,
            ShowChannelImages = c.ShowChannelImages,
            ShowHiddenChannels = c.ShowHiddenChannels,
            FavouriteChannels = c.FavouriteChannels ?? new List<long>(),
            HiddenChannels = c.HiddenChannels ?? new List<long>(),
            EnableTaskPersistence = c.EnableTaskPersistence,
            TaskPersistenceDebounceSeconds = c.TaskPersistenceDebounceSeconds,
            StaleTaskCleanupDays = c.StaleTaskCleanupDays,
            AutoResumeOnStartup = c.AutoResumeOnStartup,
            EnableVideoTranscoding = c.EnableVideoTranscoding,
            EnableRefreshOwnChannels = c.EnableRefreshOwnChannels,
            RefreshOneTypeAtATime = c.RefreshOneTypeAtATime,
            EnableMemorySplitUpload = c.EnableMemorySplitUpload,
            MemorySplitSizeGB = c.MemorySplitSizeGB,
            ParallelTransfers = c.ParallelTransfers,
            EnableMultiConnectionDownloads = c.EnableMultiConnectionDownloads,
            DownloadConnections = c.DownloadConnections,
            MultiConnectionPartSizeKB = c.MultiConnectionPartSizeKB,
            MultiConnectionBlockSizeMB = c.MultiConnectionBlockSizeMB,
            MultiConnectionMinFileSizeMB = c.MultiConnectionMinFileSizeMB,
            EnableMultiConnectionUploads = c.EnableMultiConnectionUploads,
            UploadConnections = c.UploadConnections,
            PlaybackDiskCache = TelegramDownloader.Services.Playback.PlaybackModes.Effective(c) == TelegramDownloader.Services.Playback.PlaybackModes.Disk,
            PlaybackMode = TelegramDownloader.Services.Playback.PlaybackModes.Effective(c),
            AudioPlaybackMode = TelegramDownloader.Services.Playback.PlaybackModes.IsValid(c.AudioPlaybackMode) ? c.AudioPlaybackMode : TelegramDownloader.Services.Playback.PlaybackModes.SameAsVideo,
            PlaybackBufferSeconds = c.PlaybackBufferSeconds,
            PlaybackBufferRefillPercent = c.PlaybackBufferRefillPercent,
            PlaybackBufferMaxMB = c.PlaybackBufferMaxMB,
            UseMobileFileManagerAlways = c.UseMobileFileManagerAlways,
            HasFileManagerVirtualScroll = c.hasFileManagerVirtualScroll,
            MobileApiKey = MaskSecret(c.MobileApiKey),
            MobileApiKeySet = !string.IsNullOrEmpty(c.MobileApiKey) || !string.IsNullOrEmpty(GeneralConfigStatic.tlconfig?.mobile_api_key),
            WebDavUser = c.WebDavUser,
            WebDavPasswordSet = !string.IsNullOrEmpty(c.WebDavPassword)
        };

        /// <summary><c>****</c> plus the last 4 characters (just <c>****</c> for short values); null when empty.</summary>
        public static string? MaskSecret(string? secret)
        {
            if (string.IsNullOrEmpty(secret)) return null;
            return secret.Length <= 8 ? "****" : "****" + secret[^4..];
        }
    }

    /// <summary>
    /// Partial configuration update. Only the properties present in the request
    /// body are applied; everything else keeps its current value.
    /// </summary>
    public class UpdateConfigRequest
    {
        public bool? ShouldNotify { get; set; }
        public int? TimeSleepBetweenTransactions { get; set; }
        public int? SplitSize { get; set; }
        public int? MaxSimultaneousDownloads { get; set; }
        public bool? CheckHash { get; set; }
        public int? MaxImageUploadSizeInMb { get; set; }
        public int? MaxPreloadFileSizeInMb { get; set; }
        public bool? ShouldShowCaptionPath { get; set; }
        public bool? ShouldShowLogInTerminal { get; set; }
        public string? StrmStreamingMode { get; set; }
        public bool? ShouldShowPaginatedFileChannel { get; set; }
        public bool? ShowChannelImages { get; set; }
        public bool? ShowHiddenChannels { get; set; }
        public bool? EnableTaskPersistence { get; set; }
        public int? TaskPersistenceDebounceSeconds { get; set; }
        public int? StaleTaskCleanupDays { get; set; }
        public bool? AutoResumeOnStartup { get; set; }
        public bool? EnableVideoTranscoding { get; set; }
        public bool? EnableRefreshOwnChannels { get; set; }
        public bool? RefreshOneTypeAtATime { get; set; }
        public bool? EnableMemorySplitUpload { get; set; }
        public int? MemorySplitSizeGB { get; set; }
        public int? ParallelTransfers { get; set; }
        public bool? EnableMultiConnectionDownloads { get; set; }
        public int? DownloadConnections { get; set; }
        public int? MultiConnectionPartSizeKB { get; set; }
        public int? MultiConnectionBlockSizeMB { get; set; }
        public int? MultiConnectionMinFileSizeMB { get; set; }
        public bool? EnableMultiConnectionUploads { get; set; }
        public int? UploadConnections { get; set; }
        public bool? PlaybackDiskCache { get; set; }
        public string? PlaybackMode { get; set; }
        public string? AudioPlaybackMode { get; set; }
        public int? PlaybackBufferSeconds { get; set; }
        public int? PlaybackBufferRefillPercent { get; set; }
        public int? PlaybackBufferMaxMB { get; set; }

        public bool? UseMobileFileManagerAlways { get; set; }
        public bool? HasFileManagerVirtualScroll { get; set; }

        /// <summary>Ignored (kept so older clients that still send it get no error).</summary>
        public string? DefaultWebUi { get; set; }

        /// <summary>New API key for apps. Omit to keep, empty string to remove (falls back to config.json).</summary>
        public string? MobileApiKey { get; set; }

        /// <summary>WebDAV user. Omit to keep, empty string to clear.</summary>
        public string? WebDavUser { get; set; }

        /// <summary>WebDAV password (write-only). Omit to keep, empty string to clear.</summary>
        public string? WebDavPassword { get; set; }

        public bool? LibraryEnabled { get; set; }
        public string? LibraryLanguage { get; set; }
        public bool? LibraryAutoScan { get; set; }
        public List<long>? LibraryIncludedChannels { get; set; }
        public List<long>? LibraryExcludedChannels { get; set; }
        /// <summary>Replaces the whole list of topic selections (<c>channelId</c>, <c>topics</c>).</summary>
        public List<LibraryChannelTopics>? LibraryChannelTopics { get; set; }
        public double? LibraryWatchedThreshold { get; set; }
        /// <summary>Per provider: <c>enabled</c>, <c>apiKey</c> (omit to keep, empty to clear) and <c>priority</c>.</summary>
        public List<LibraryProviderConfigDto>? LibraryProviders { get; set; }
        /// <summary>Replaces the whole list of folder rules (<c>channelId</c>, <c>path</c>, <c>kind</c>).</summary>
        public List<LibraryFolderRule>? LibraryFolderRules { get; set; }
        /// <summary>Replaces the built-in name cleanup rules turned on.</summary>
        public List<string>? LibraryCleanupPresets { get; set; }
        /// <summary>Replaces the user's own name cleanup rules. An invalid regular expression is refused with 400.</summary>
        public List<LibraryCleanupRule>? LibraryCleanupRules { get; set; }

        public bool? AudiobooksEnabled { get; set; }
        public bool? AudiobookAutoScan { get; set; }
        public string? AudiobookLanguage { get; set; }
        public string? AudibleRegion { get; set; }
        /// <summary>Per book provider (<c>itunes</c>, <c>google</c>, <c>openlibrary</c>, <c>audible</c>): <c>enabled</c>, <c>apiKey</c> (omit to keep, empty to clear) and <c>priority</c>.</summary>
        public List<LibraryProviderConfigDto>? AudiobookProviders { get; set; }
    }

    /// <summary>One application log record.</summary>
    public class LogEntryDto
    {
        public string Id { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; }
        public string? Level { get; set; }
        public string? Message { get; set; }
        public string? Logger { get; set; }
        public string? Exception { get; set; }
        public string? Version { get; set; }
    }

    /// <summary>Query string for <c>GET /api/v1/system/logs</c>.</summary>
    public class LogQuery : PagedQuery
    {
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }

        /// <summary><c>Verbose</c>, <c>Debug</c>, <c>Information</c>, <c>Warning</c>, <c>Error</c>, <c>Fatal</c>.</summary>
        public string? Level { get; set; }

        public string? Logger { get; set; }
        public string? Version { get; set; }
        public string? Search { get; set; }
    }

    /// <summary>A shared file collection published by another user.</summary>
    public class SharedCollectionDto
    {
        public string Id { get; set; } = string.Empty;
        public string? Name { get; set; }
        public string? Description { get; set; }
        public string? ChannelId { get; set; }
        public string? CollectionId { get; set; }
        public DateTime DateCreated { get; set; }
        public DateTime DateModified { get; set; }
    }

    /// <summary>Body of <c>POST /api/v1/shares/import</c>.</summary>
    public class ImportSharedRequest
    {
        /// <summary>Share payload, normally obtained from <c>GET /api/file/share/{id}</c>.</summary>
        public ShareFilesModel Share { get; set; } = new();
    }

    /// <summary>Body of <c>POST /api/v1/channels/{id}/strm</c>.</summary>
    public class CreateStrmRequest
    {
        /// <summary>Channel folder to export, e.g. <c>/movies/</c>.</summary>
        public string Path { get; set; } = "/";

        /// <summary>Base URL written inside the .strm files. Defaults to the request host.</summary>
        public string? Host { get; set; }

        /// <summary>
        /// When set, .strm files are written to this folder under the server local
        /// root instead of being returned as a zip download link.
        /// </summary>
        public string? DestinationFolder { get; set; }
    }
}

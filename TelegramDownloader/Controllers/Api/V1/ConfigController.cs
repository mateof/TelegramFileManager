using Microsoft.AspNetCore.Mvc;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services.Playback;

namespace TelegramDownloader.Controllers.Api.V1
{
    /// <summary>
    /// Application settings: transfer tuning, streaming behaviour, task
    /// persistence and the WebDAV bridge.
    ///
    /// Settings are global and shared with the web UI: changing them here
    /// changes them everywhere. Secrets are never returned: the API key comes
    /// back masked and the WebDAV password only as <c>webDavPasswordSet</c>.
    /// Changing <c>mobileApiKey</c> takes effect on the next request, so the
    /// caller must switch to the new key right away.
    /// </summary>
    [Route("api/v1/config")]
    [Tags("Configuration")]
    public class ConfigController : ApiV1ControllerBase
    {
        private readonly IDbService _db;
        private readonly ILogger<ConfigController> _logger;

        public ConfigController(IDbService db, ILogger<ConfigController> logger)
        {
            _db = db;
            _logger = logger;
        }

        /// <summary>Reads the current configuration.</summary>
        [HttpGet]
        [ProducesResponseType(typeof(ApiResult<AppConfigDto>), StatusCodes.Status200OK)]
        public IActionResult Get() => OkResult(AppConfigDto.From(GeneralConfigStatic.config));

        /// <summary>
        /// Updates the configuration. Only the fields present in the body are
        /// applied, so a client can change one setting without reading the rest.
        /// </summary>
        /// <remarks>
        /// A few values are clamped server-side: <c>memorySplitSizeGB</c> is
        /// capped by the Telegram file-size limit of the account (4 GB for
        /// Premium, 2 GB otherwise) and by <c>splitSize</c>. The response always
        /// returns the effective configuration after clamping.
        /// </remarks>
        [HttpPatch]
        [ProducesResponseType(typeof(ApiResult<AppConfigDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Update([FromBody] UpdateConfigRequest request)
        {
            if (request == null)
                return BadRequestResult("A configuration body is required");

            try
            {
                var c = GeneralConfigStatic.config;

                if (request.ShouldNotify.HasValue) c.ShouldNotify = request.ShouldNotify.Value;
                if (request.TimeSleepBetweenTransactions.HasValue) c.TimeSleepBetweenTransactions = request.TimeSleepBetweenTransactions.Value;
                if (request.SplitSize.HasValue) c.SplitSize = request.SplitSize.Value;
                if (request.MaxSimultaneousDownloads.HasValue) c.MaxSimultaneousDownloads = Math.Max(1, request.MaxSimultaneousDownloads.Value);
                if (request.CheckHash.HasValue) c.CheckHash = request.CheckHash.Value;
                if (request.MaxImageUploadSizeInMb.HasValue) c.MaxImageUploadSizeInMb = request.MaxImageUploadSizeInMb.Value;
                if (request.MaxPreloadFileSizeInMb.HasValue) c.MaxPreloadFileSizeInMb = request.MaxPreloadFileSizeInMb.Value;
                if (request.ShouldShowCaptionPath.HasValue) c.ShouldShowCaptionPath = request.ShouldShowCaptionPath.Value;
                if (request.ShouldShowLogInTerminal.HasValue) c.ShouldShowLogInTerminal = request.ShouldShowLogInTerminal.Value;

                if (!string.IsNullOrWhiteSpace(request.StrmStreamingMode))
                {
                    if (!Enum.TryParse<StreamingMode>(request.StrmStreamingMode, true, out var mode))
                        return BadRequestResult("strmStreamingMode must be DirectStream, ProgressiveCache or Preload");
                    c.StrmStreamingMode = mode;
                }

                if (request.ShouldShowPaginatedFileChannel.HasValue) c.ShouldShowPaginatedFileChannel = request.ShouldShowPaginatedFileChannel.Value;
                if (request.ShowChannelImages.HasValue) c.ShowChannelImages = request.ShowChannelImages.Value;
                if (request.ShowHiddenChannels.HasValue) c.ShowHiddenChannels = request.ShowHiddenChannels.Value;

                if (request.EnableTaskPersistence.HasValue) c.EnableTaskPersistence = request.EnableTaskPersistence.Value;
                if (request.TaskPersistenceDebounceSeconds.HasValue) c.TaskPersistenceDebounceSeconds = request.TaskPersistenceDebounceSeconds.Value;
                if (request.StaleTaskCleanupDays.HasValue) c.StaleTaskCleanupDays = request.StaleTaskCleanupDays.Value;
                if (request.AutoResumeOnStartup.HasValue) c.AutoResumeOnStartup = request.AutoResumeOnStartup.Value;

                if (request.EnableVideoTranscoding.HasValue) c.EnableVideoTranscoding = request.EnableVideoTranscoding.Value;
                if (request.EnableRefreshOwnChannels.HasValue) c.EnableRefreshOwnChannels = request.EnableRefreshOwnChannels.Value;
                if (request.RefreshOneTypeAtATime.HasValue) c.RefreshOneTypeAtATime = request.RefreshOneTypeAtATime.Value;

                if (request.EnableMemorySplitUpload.HasValue) c.EnableMemorySplitUpload = request.EnableMemorySplitUpload.Value;
                if (request.MemorySplitSizeGB.HasValue) c.MemorySplitSizeGB = request.MemorySplitSizeGB.Value;
                if (request.ParallelTransfers.HasValue) c.ParallelTransfers = Math.Clamp(request.ParallelTransfers.Value, 1, 16);

                if (request.EnableMultiConnectionDownloads.HasValue) c.EnableMultiConnectionDownloads = request.EnableMultiConnectionDownloads.Value;
                if (request.DownloadConnections.HasValue) c.DownloadConnections = Math.Clamp(request.DownloadConnections.Value, 2, 8);
                if (request.MultiConnectionPartSizeKB.HasValue) c.MultiConnectionPartSizeKB = request.MultiConnectionPartSizeKB.Value;
                if (request.MultiConnectionBlockSizeMB.HasValue) c.MultiConnectionBlockSizeMB = Math.Clamp(request.MultiConnectionBlockSizeMB.Value, 1, 16);
                if (request.MultiConnectionMinFileSizeMB.HasValue) c.MultiConnectionMinFileSizeMB = request.MultiConnectionMinFileSizeMB.Value;
                if (request.EnableMultiConnectionUploads.HasValue) c.EnableMultiConnectionUploads = request.EnableMultiConnectionUploads.Value;
                if (request.UploadConnections.HasValue) c.UploadConnections = Math.Clamp(request.UploadConnections.Value, 2, 8);
                if (request.PlaybackDiskCache.HasValue)
                {
                    // Older clients only know the switch: disk or straight from Telegram.
                    c.PlaybackDiskCache = request.PlaybackDiskCache.Value;
                    c.PlaybackMode = c.PlaybackDiskCache ? PlaybackModes.Disk : PlaybackModes.Direct;
                }
                if (request.PlaybackMode != null)
                {
                    var mode = request.PlaybackMode.Trim().ToLowerInvariant();
                    if (!PlaybackModes.IsValid(mode))
                        return BadRequestResult("playbackMode must be disk, direct or buffer");
                    c.PlaybackMode = mode;
                    c.PlaybackDiskCache = mode == PlaybackModes.Disk;
                }
                if (request.AudioPlaybackMode != null)
                {
                    var mode = request.AudioPlaybackMode.Trim().ToLowerInvariant();
                    if (mode != PlaybackModes.SameAsVideo && !PlaybackModes.IsValid(mode))
                        return BadRequestResult("audioPlaybackMode must be same, disk, direct or buffer");
                    c.AudioPlaybackMode = mode == PlaybackModes.SameAsVideo ? null : mode;
                }
                if (request.PlaybackBufferSeconds.HasValue) c.PlaybackBufferSeconds = Math.Clamp(request.PlaybackBufferSeconds.Value, 10, 900);
                if (request.PlaybackBufferRefillPercent.HasValue) c.PlaybackBufferRefillPercent = Math.Clamp(request.PlaybackBufferRefillPercent.Value, 10, 100);
                if (request.PlaybackBufferMaxMB.HasValue) c.PlaybackBufferMaxMB = Math.Clamp(request.PlaybackBufferMaxMB.Value, 16, 4096);

                if (request.UseMobileFileManagerAlways.HasValue) c.UseMobileFileManagerAlways = request.UseMobileFileManagerAlways.Value;
                if (request.HasFileManagerVirtualScroll.HasValue) c.hasFileManagerVirtualScroll = request.HasFileManagerVirtualScroll.Value;
                // request.DefaultWebUi is accepted and ignored (older clients): the
                // classic interface was removed, / always goes to the web app.
                if (request.MobileApiKey != null)
                {
                    var key = request.MobileApiKey.Trim();
                    if (key.Length > 0 && key.Length < 8)
                        return BadRequestResult("mobileApiKey must have at least 8 characters");
                    c.MobileApiKey = key.Length == 0 ? null : key;
                }
                if (request.WebDavUser != null) c.WebDavUser = string.IsNullOrWhiteSpace(request.WebDavUser) ? null : request.WebDavUser.Trim();
                if (request.WebDavPassword != null) c.WebDavPassword = request.WebDavPassword.Length == 0 ? null : request.WebDavPassword;

                if (request.LibraryEnabled.HasValue) c.LibraryEnabled = request.LibraryEnabled.Value;
                if (request.LibraryLanguage != null) c.LibraryLanguage = string.IsNullOrWhiteSpace(request.LibraryLanguage) ? "en-US" : request.LibraryLanguage.Trim();
                if (request.LibraryAutoScan.HasValue) c.LibraryAutoScan = request.LibraryAutoScan.Value;
                if (request.LibraryIncludedChannels != null) c.LibraryIncludedChannels = request.LibraryIncludedChannels.Distinct().ToList();
                if (request.LibraryExcludedChannels != null) c.LibraryExcludedChannels = request.LibraryExcludedChannels.Distinct().ToList();
                if (request.LibraryChannelTopics != null)
                {
                    if (request.LibraryChannelTopics.Any(s => s == null || s.ChannelId == 0))
                        return BadRequestResult("Each topic selection needs a channelId");
                    if (request.LibraryChannelTopics.Any(s => s.Topics?.Any(t => t <= 0) == true))
                        return BadRequestResult("Topic ids must be positive");
                    // One entry per group; a group without topics is scanned whole, so it is not kept.
                    c.LibraryChannelTopics = request.LibraryChannelTopics
                        .GroupBy(s => s.ChannelId)
                        .Select(g => new LibraryChannelTopics { ChannelId = g.Key, Topics = g.SelectMany(s => s.Topics ?? new List<int>()).Distinct().OrderBy(t => t).ToList() })
                        .Where(s => s.Topics.Count > 0)
                        .ToList();
                }
                if (request.LibraryWatchedThreshold.HasValue) c.LibraryWatchedThreshold = Math.Clamp(request.LibraryWatchedThreshold.Value, 0.5, 1.0);
                if (request.LibraryProviders != null)
                {
                    var providers = Services.Library.MetadataProviderRegistry.EffectiveConfigs(c);
                    foreach (var update in request.LibraryProviders)
                    {
                        var target = providers.FirstOrDefault(p => p.Id.Equals(update.Id, StringComparison.OrdinalIgnoreCase));
                        if (target == null)
                            return BadRequestResult($"Unknown metadata provider '{update.Id}'");
                        if (update.Enabled.HasValue) target.Enabled = update.Enabled.Value;
                        if (update.ApiKey != null) target.ApiKey = update.ApiKey.Trim();
                        if (update.Priority.HasValue) target.Priority = update.Priority.Value;
                    }
                    c.LibraryProviders = providers;
                }
                if (request.LibraryFolderRules != null)
                {
                    var rules = new List<LibraryFolderRule>();
                    foreach (var rule in request.LibraryFolderRules)
                    {
                        if (rule.ChannelId == 0) return BadRequestResult("Each folder rule needs a channelId");
                        if (!Services.Library.LibraryRuleKind.IsValid(rule.Kind))
                            return BadRequestResult("Folder rule kind must be movie, series, audiobook or ignore");
                        if (rule.TopicId <= 0) return BadRequestResult("The topic of a rule must be positive");
                        // A topic rule covers the whole topic, whatever the folder
                        var path = rule.TopicId != null ? "/" : Services.Library.LibraryFolderRules.Normalize(rule.Path);
                        // Without a title keeps the one it has, for clients that do not know about titles; an empty one clears it
                        var titled = rule.ProviderId == null ? Services.Library.LibraryFolderRules.Find(c.LibraryFolderRules, rule.ChannelId, path, rule.TopicId) : rule;
                        var updated = new LibraryFolderRule { ChannelId = rule.ChannelId, Path = path, TopicId = rule.TopicId, Kind = rule.Kind };
                        if (updated.Kind == Services.Library.LibraryRuleKind.Series && titled?.TitleKey != null)
                        {
                            updated.Provider = titled.Provider;
                            updated.ProviderId = titled.ProviderId;
                            updated.Title = titled.Title;
                            updated.Year = titled.Year;
                        }
                        rules = Services.Library.LibraryFolderRules.With(rules, rule.ChannelId, path, updated, rule.TopicId);
                    }
                    c.LibraryFolderRules = rules;
                }
                if (request.LibraryCleanupPresets != null)
                {
                    var unknown = request.LibraryCleanupPresets.FirstOrDefault(p => !Services.Library.NameCleaner.IsPreset(p));
                    if (unknown != null)
                        return BadRequestResult($"Unknown name cleanup rule '{unknown}'", detail: "Valid rules: " + string.Join(", ", Services.Library.NameCleaner.Presets.Select(p => p.Id)));
                    c.LibraryCleanupPresets = request.LibraryCleanupPresets.Distinct().ToList();
                }
                if (request.LibraryCleanupRules != null)
                {
                    if (request.LibraryCleanupRules.Count > Services.Library.NameCleaner.MaxRules)
                        return BadRequestResult($"At most {Services.Library.NameCleaner.MaxRules} name cleanup rules");
                    var cleanup = new List<LibraryCleanupRule>();
                    for (var i = 0; i < request.LibraryCleanupRules.Count; i++)
                    {
                        var rule = request.LibraryCleanupRules[i] ?? new LibraryCleanupRule();
                        var cleaned = new LibraryCleanupRule
                        {
                            Pattern = rule.Pattern ?? string.Empty,
                            Mode = string.IsNullOrWhiteSpace(rule.Mode) ? Services.Library.NameCleaner.Remove : rule.Mode.Trim().ToLowerInvariant(),
                            Replacement = string.IsNullOrEmpty(rule.Replacement) ? null : rule.Replacement,
                            Enabled = rule.Enabled
                        };
                        if (Services.Library.NameCleaner.Validate(cleaned) is string error)
                            return BadRequestResult($"Name cleanup rule {i + 1}: {error}");
                        cleanup.Add(cleaned);
                    }
                    c.LibraryCleanupRules = cleanup;
                }

                if (request.AudiobooksEnabled.HasValue) c.AudiobooksEnabled = request.AudiobooksEnabled.Value;
                if (request.AudiobookAutoScan.HasValue) c.AudiobookAutoScan = request.AudiobookAutoScan.Value;
                if (request.AudiobookLanguage != null)
                {
                    var language = request.AudiobookLanguage.Trim().Split('-', '_')[0].ToLowerInvariant();
                    if (language.Length != 2 || !language.All(char.IsLetter))
                        return BadRequestResult("audiobookLanguage must be a two-letter language code like es or en");
                    c.AudiobookLanguage = language;
                }
                if (request.AudibleRegion != null)
                {
                    if (!Services.Audiobooks.AudibleProvider.Regions.ContainsKey(request.AudibleRegion.Trim()))
                        return BadRequestResult("audibleRegion must be one of " + string.Join(", ", Services.Audiobooks.AudibleProvider.Regions.Keys));
                    c.AudibleRegion = request.AudibleRegion.Trim().ToLowerInvariant();
                }
                if (request.AudiobookProviders != null)
                {
                    var providers = Services.Audiobooks.BookProviderRegistry.EffectiveConfigs(c);
                    foreach (var update in request.AudiobookProviders)
                    {
                        var target = providers.FirstOrDefault(p => p.Id.Equals(update.Id, StringComparison.OrdinalIgnoreCase));
                        if (target == null)
                            return BadRequestResult($"Unknown book provider '{update.Id}'");
                        if (update.Enabled.HasValue) target.Enabled = update.Enabled.Value;
                        if (update.ApiKey != null) target.ApiKey = update.ApiKey.Trim();
                        if (update.Priority.HasValue) target.Priority = update.Priority.Value;
                    }
                    c.AudiobookProviders = providers;
                }

                await GeneralConfigStatic.SaveChanges(_db, c);

                return OkResult(AppConfigDto.From(GeneralConfigStatic.config), "Configuration saved");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating the configuration");
                return ErrorResult("Could not update the configuration", ex);
            }
        }

    }
}

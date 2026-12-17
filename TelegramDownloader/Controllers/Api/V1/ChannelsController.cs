using Microsoft.AspNetCore.Mvc;
using TelegramDownloader.Data;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services.Audiobooks;
using TelegramDownloader.Services.Library;
using TelegramDownloader.Services.WebAuth;
using TL;

namespace TelegramDownloader.Controllers.Api.V1
{
    /// <summary>
    /// Telegram chats, channels and groups: discovery, favourites, folders,
    /// creation and deletion, message history and index refresh.
    ///
    /// A "channel" in this API is any Telegram peer the account can see. When
    /// the app indexes a channel it creates a MongoDB database named after the
    /// channel id; that database is what the <c>files</c> endpoints browse.
    /// </summary>
    [Route("api/v1/channels")]
    [Tags("Channels")]
    [RequireTelegramSession]
    public class ChannelsController : ApiV1ControllerBase
    {
        private readonly ITelegramService _telegram;
        private readonly IFileService _files;
        private readonly IDbService _db;
        private readonly LibraryScanService _library;
        private readonly AudiobookScanService _audiobooks;
        private readonly ILogger<ChannelsController> _logger;

        public ChannelsController(
            ITelegramService telegram,
            IFileService files,
            IDbService db,
            LibraryScanService library,
            AudiobookScanService audiobooks,
            ILogger<ChannelsController> logger)
        {
            _telegram = telegram;
            _files = files;
            _db = db;
            _library = library;
            _audiobooks = audiobooks;
            _logger = logger;
        }

        /// <summary>
        /// The channel's index is gone: its movies, series and audiobooks leave
        /// the library (those with files in other channels stay with them).
        /// </summary>
        private async Task ForgetInLibraryAsync(long channelId)
        {
            try
            {
                await _library.ForgetChannelAsync(channelId);
                await _audiobooks.ForgetChannelAsync(channelId);
            }
            catch (Exception ex)
            {
                // The next full library scan forgets them too
                _logger.LogWarning(ex, "Could not remove channel {Id} from the library", channelId);
            }
        }

        /// <summary>Lists the chats the signed-in account can access.</summary>
        /// <remarks>
        /// Set <paramref name="onlySaved"/> to list only the channels that
        /// already have a local file index, which is what the file manager
        /// navigates. Sorting accepts <c>name</c> (default) and <c>id</c>.
        /// </remarks>
        /// <param name="query">Paging and sorting.</param>
        /// <param name="onlySaved">Only channels with a local index.</param>
        /// <param name="favoritesOnly">Only channels marked as favourite.</param>
        /// <param name="hiddenOnly">Only channels marked as hidden.</param>
        /// <param name="includeHidden">Include hidden channels even when the "show hidden channels" setting is off.</param>
        /// <param name="search">Case-insensitive substring match on the name.</param>
        [HttpGet]
        [ProducesResponseType(typeof(ApiResult<List<ApiChannelDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> List(
            [FromQuery] PagedQuery query,
            [FromQuery] bool onlySaved = false,
            [FromQuery] bool favoritesOnly = false,
            [FromQuery] bool hiddenOnly = false,
            [FromQuery] bool includeHidden = false,
            [FromQuery] string? search = null)
        {
            try
            {
                var chats = onlySaved
                    ? await _telegram.getAllSavedChats()
                    : await _telegram.getAllChats();

                // TelegramService.getAllSavedChats only respects the in-memory
                // chat cache; it does NOT filter by local index. Cross-reference
                // with the actual Mongo databases so onlySaved is honoured and
                // HasDatabase is reliable in the response.
                var indexedIds = await GetIndexedChannelIdsAsync();

                var favourites = GeneralConfigStatic.config.FavouriteChannels ?? new List<long>();
                var hidden = GeneralConfigStatic.config.HiddenChannels ?? new List<long>();
                var items = (chats ?? new List<ChatViewBase>())
                    .Where(c => c?.chat != null)
                    .Where(c => !onlySaved || indexedIds.Contains(c.chat.ID))
                    .Select(c =>
                    {
                        var dto = ApiChannelDto.FromChatViewBase(
                            c,
                            isFavorite: favourites.Contains(c.chat.ID),
                            isOwner: SafeIsOwner(c.chat.ID),
                            isHidden: hidden.Contains(c.chat.ID));
                        dto.HasDatabase = indexedIds.Contains(c.chat.ID);
                        return dto;
                    })
                    .ToList();

                if (favoritesOnly)
                    items = items.Where(c => c.IsFavorite).ToList();

                // A user sees the channels it was given (hidden or not), or with
                // "all channels" every one that is not hidden.
                var me = HttpContext.GetCurrentUser();
                if (!me.IsAdmin)
                    items = items.Where(c => me.MayBrowseChannel(c.Id)).ToList();
                // Hidden channels are excluded unless explicitly requested or the
                // "show hidden channels" setting is on.
                else if (hiddenOnly)
                    items = items.Where(c => c.IsHidden).ToList();
                else if (!includeHidden && !GeneralConfigStatic.config.ShowHiddenChannels)
                    items = items.Where(c => !c.IsHidden).ToList();

                if (!string.IsNullOrWhiteSpace(search))
                    items = items.Where(c => c.Name.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();

                items = (query.SortBy?.ToLowerInvariant(), query.SortDescending) switch
                {
                    ("id", true) => items.OrderByDescending(c => c.Id).ToList(),
                    ("id", false) => items.OrderBy(c => c.Id).ToList(),
                    (_, true) => items.OrderByDescending(c => c.Name).ToList(),
                    _ => items.OrderBy(c => c.Name).ToList()
                };

                var (page, info) = Paginate(items, query);
                return OkPaged(page, info);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error listing channels");
                return ErrorResult("Could not list the channels", ex);
            }
        }

        /// <summary>Lists chats grouped by their Telegram folder (chat filter).</summary>
        [HttpGet("folders")]
        [ProducesResponseType(typeof(ApiResult<ApiChannelsWithFoldersDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Folders()
        {
            try
            {
                var data = await _telegram.getChatsWithFolders();
                var favourites = GeneralConfigStatic.config.FavouriteChannels ?? new List<long>();
                var hidden = GeneralConfigStatic.config.HiddenChannels ?? new List<long>();
                var showHidden = GeneralConfigStatic.config.ShowHiddenChannels;
                var indexedIds = await GetIndexedChannelIdsAsync();

                ApiChannelDto ToDto(ChatViewBase c)
                {
                    var dto = ApiChannelDto.FromChatViewBase(c, favourites.Contains(c.chat.ID), SafeIsOwner(c.chat.ID), hidden.Contains(c.chat.ID));
                    dto.HasDatabase = indexedIds.Contains(c.chat.ID);
                    return dto;
                }
                bool Visible(ChatViewBase c) => c?.chat != null && (showHidden || !hidden.Contains(c.chat.ID));

                var dto = new ApiChannelsWithFoldersDto
                {
                    Folders = (data?.Folders ?? new List<ChatFolderView>()).Select(f => new ApiChannelFolderDto
                    {
                        Id = f.Id,
                        Title = f.Title,
                        IconEmoji = f.IconEmoji,
                        Channels = (f.Chats ?? new List<ChatViewBase>())
                            .Where(Visible)
                            .Select(ToDto)
                            .ToList()
                    }).ToList(),
                    Ungrouped = (data?.UngroupedChats ?? new List<ChatViewBase>())
                        .Where(Visible)
                        .Select(ToDto)
                        .ToList()
                };
                dto.TotalChannels = dto.Folders.Sum(f => f.ChannelCount) + dto.Ungrouped.Count;

                return OkResult(dto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error listing channel folders");
                return ErrorResult("Could not list the channel folders", ex);
            }
        }

        /// <summary>Lists the favourite channels.</summary>
        [HttpGet("favorites")]
        [ProducesResponseType(typeof(ApiResult<List<ApiChannelDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Favorites([FromQuery] bool refresh = true)
        {
            try
            {
                var chats = await _telegram.GetFouriteChannels(refresh);
                var indexedIds = await GetIndexedChannelIdsAsync();
                var hidden = GeneralConfigStatic.config.HiddenChannels ?? new List<long>();
                var items = (chats ?? new List<ChatViewBase>())
                    .Where(c => c?.chat != null)
                    .Select(c =>
                    {
                        var dto = ApiChannelDto.FromChatViewBase(c, isFavorite: true, isOwner: SafeIsOwner(c.chat.ID), isHidden: hidden.Contains(c.chat.ID));
                        dto.HasDatabase = indexedIds.Contains(c.chat.ID);
                        return dto;
                    })
                    .OrderBy(c => c.Name)
                    .ToList();
                return OkResult(items);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error listing favourite channels");
                return ErrorResult("Could not list the favourite channels", ex);
            }
        }

        /// <summary>Marks a channel as favourite.</summary>
        [HttpPost("{id}/favorite")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> AddFavorite(long id)
        {
            try
            {
                await _telegram.AddFavouriteChannel(id);
                return OkEmpty("Channel added to favourites");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error adding channel {Id} to favourites", id);
                return ErrorResult("Could not add the channel to favourites", ex);
            }
        }

        /// <summary>Removes a channel from the favourites.</summary>
        [HttpDelete("{id}/favorite")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> RemoveFavorite(long id)
        {
            try
            {
                await _telegram.RemoveFavouriteChannel(id);
                return OkEmpty("Channel removed from favourites");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error removing channel {Id} from favourites", id);
                return ErrorResult("Could not remove the channel from favourites", ex);
            }
        }

        /// <summary>Lists the hidden channels.</summary>
        [HttpGet("hidden")]
        [ProducesResponseType(typeof(ApiResult<List<ApiChannelDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Hidden()
        {
            try
            {
                var chats = await _telegram.GetHiddenChannels();
                var indexedIds = await GetIndexedChannelIdsAsync();
                var favourites = GeneralConfigStatic.config.FavouriteChannels ?? new List<long>();
                var items = (chats ?? new List<ChatViewBase>())
                    .Where(c => c?.chat != null)
                    .Select(c =>
                    {
                        var dto = ApiChannelDto.FromChatViewBase(c, favourites.Contains(c.chat.ID), SafeIsOwner(c.chat.ID), isHidden: true);
                        dto.HasDatabase = indexedIds.Contains(c.chat.ID);
                        return dto;
                    })
                    .OrderBy(c => c.Name)
                    .ToList();
                return OkResult(items);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error listing hidden channels");
                return ErrorResult("Could not list the hidden channels", ex);
            }
        }

        /// <summary>Hides a channel from the channel lists.</summary>
        [HttpPost("{id}/hidden")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> AddHidden(long id)
        {
            try
            {
                await _telegram.AddHiddenChannel(id);
                return OkEmpty("Channel hidden");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error hiding channel {Id}", id);
                return ErrorResult("Could not hide the channel", ex);
            }
        }

        /// <summary>Unhides a channel.</summary>
        [HttpDelete("{id}/hidden")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> RemoveHidden(long id)
        {
            try
            {
                await _telegram.RemoveHiddenChannel(id);
                return OkEmpty("Channel unhidden");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error unhiding channel {Id}", id);
                return ErrorResult("Could not unhide the channel", ex);
            }
        }

        /// <summary>Details and indexed-content statistics of one channel.</summary>
        [HttpGet("{id}")]
        [ProducesResponseType(typeof(ApiResult<ApiChannelDetailDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Get(string id)
        {
            if (!long.TryParse(id, out var channelId))
                return BadRequestResult("The channel id must be numeric");

            try
            {
                var (name, exists) = _telegram.GetChannelInfo(channelId);
                if (!exists && name == null)
                    return NotFoundResult("Channel not found", ApiErrorCodes.ChannelNotFound);

                var isOwner = SafeIsOwner(channelId);
                var dto = new ApiChannelDetailDto
                {
                    Id = channelId,
                    Name = name ?? channelId.ToString(),
                    IsOwner = isOwner,
                    IsFavorite = (GeneralConfigStatic.config.FavouriteChannels ?? new List<long>()).Contains(channelId),
                    IsHidden = (GeneralConfigStatic.config.HiddenChannels ?? new List<long>()).Contains(channelId),
                    ImageUrl = $"/api/channel/image/{channelId}",
                    IsRefreshing = _files.isChannelRefreshing(id),
                    CanRefresh = !_telegram.isMyChat(channelId) || GeneralConfigStatic.config.EnableRefreshOwnChannels
                };

                try
                {
                    var all = await _db.getAllDatabaseData(id);
                    dto.HasDatabase = all != null;
                    if (all != null)
                    {
                        var files = all.Where(f => f.IsFile).ToList();
                        dto.FileCount = files.Count;
                        dto.FolderCount = all.Count - files.Count;
                        dto.TotalSize = files.Sum(f => f.Size);
                        dto.TotalSizeText = Services.HelperService.SizeSuffix(dto.TotalSize);
                        dto.AudioCount = files.Count(f => ApiFileDto.CategoryOf(f.Type) == "Audio");
                        dto.VideoCount = files.Count(f => ApiFileDto.CategoryOf(f.Type) == "Video");
                        dto.PhotoCount = files.Count(f => ApiFileDto.CategoryOf(f.Type) == "Photo");
                        dto.DocumentCount = files.Count(f => ApiFileDto.CategoryOf(f.Type) == "Document");
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Channel {Id} has no local index yet", id);
                    dto.HasDatabase = false;
                }

                return OkResult(dto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading channel {Id}", id);
                return ErrorResult("Could not read the channel", ex);
            }
        }

        /// <summary>Creates a Telegram channel owned by the signed-in account.</summary>
        /// <remarks>
        /// With <c>createDatabase: true</c> (the default) the local file index is
        /// created at the same time, so the channel can be used as a storage
        /// target immediately.
        /// </remarks>
        [HttpPost]
        [ProducesResponseType(typeof(ApiResult<ApiChannelDto>), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Create([FromBody] CreateChannelRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Title))
                return BadRequestResult("A channel title is required");

            try
            {
                var channel = await _telegram.CreateChannel(request.Title.Trim(), request.About ?? string.Empty);
                if (channel == null)
                    return ErrorResult("Telegram did not return the created channel");

                if (request.CreateDatabase)
                    await _files.CreateDatabase(channel.ID.ToString());

                var dto = new ApiChannelDto
                {
                    Id = channel.ID,
                    Name = channel.title,
                    Type = channel.IsGroup ? "group" : "channel",
                    IsOwner = true,
                    ImageUrl = $"/api/channel/image/{channel.ID}",
                    HasDatabase = request.CreateDatabase
                };

                return StatusCode(StatusCodes.Status201Created, ApiResult<ApiChannelDto>.Ok(dto, "Channel created"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating channel {Title}", request.Title);
                return ErrorResult("Could not create the channel", ex);
            }
        }

        /// <summary>Creates the local file index (MongoDB database) for a channel.</summary>
        [HttpPost("{id}/database")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> CreateDatabase(string id)
        {
            try
            {
                await _files.CreateDatabase(id);
                return OkEmpty("Channel database created");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating database for channel {Id}", id);
                return ErrorResult("Could not create the channel database", ex);
            }
        }

        /// <summary>Drops the local file index of a channel.</summary>
        /// <remarks>
        /// Only the local index is removed: the files stay in Telegram, but the
        /// app forgets the folder structure until the channel is refreshed again.
        /// </remarks>
        [HttpDelete("{id}/database")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> DeleteDatabase(string id)
        {
            try
            {
                await _db.deleteDatabase(id);
                if (long.TryParse(id, out var channelId))
                    await ForgetInLibraryAsync(channelId);
                return OkEmpty("Channel database deleted");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting database for channel {Id}", id);
                return ErrorResult("Could not delete the channel database", ex);
            }
        }

        /// <summary>Leaves a channel, and optionally deletes it.</summary>
        /// <remarks>
        /// With <c>deleteOnTelegram: true</c> the channel is deleted for every
        /// member, which only works when the account owns it. This is
        /// irreversible and also destroys the files stored inside.
        /// </remarks>
        [HttpPost("{id}/leave")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> Leave(long id, [FromBody] ChannelDeleteRequest? request)
        {
            request ??= new ChannelDeleteRequest();
            try
            {
                if (request.DeleteOnTelegram)
                {
                    if (!_telegram.isChannelOwner(id))
                        return ForbiddenResult("Only the channel owner can delete it");
                    await _telegram.DeleteChannel(id);
                }
                else
                {
                    await _telegram.LeaveChannel(id);
                }

                if (request.DeleteLocalDatabase)
                {
                    try
                    {
                        await _db.deleteDatabase(id.ToString());
                        await ForgetInLibraryAsync(id);
                    }
                    catch (Exception ex) { _logger.LogWarning(ex, "Could not drop the local database of channel {Id}", id); }
                }

                return OkEmpty(request.DeleteOnTelegram ? "Channel deleted" : "Channel left");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error leaving/deleting channel {Id}", id);
                return ErrorResult("Could not leave or delete the channel", ex);
            }
        }

        /// <summary>Scans the channel on Telegram and indexes new files.</summary>
        /// <remarks>
        /// The scan runs in the background and can take minutes on large
        /// channels. Poll <c>GET /api/v1/channels/{id}/refresh</c> for the state,
        /// and watch the <c>transfers</c> hub for the resulting activity. Only
        /// files that are not indexed yet are added, so calling this repeatedly
        /// is safe.
        /// </remarks>
        [HttpPost("{id}/refresh")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status202Accepted)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status409Conflict)]
        public IActionResult Refresh(string id, [FromBody] RefreshChannelRequest? request)
        {
            request ??= new RefreshChannelRequest();
            if (!request.ToOptions().HasAnySelection)
                return BadRequestResult("Select at least one media type to fetch");

            // Check-and-mark is atomic, so two simultaneous requests cannot both start.
            if (!_files.tryStartChannelRefresh(id, request.Force, request.ToOptions(), out Task refreshTask))
                return ConflictResult("This channel is already being refreshed", ApiErrorCodes.AlreadyRunning);

            // Fire and forget: the scan is long running and reports through the
            // notification/transfer pipeline.
            _ = refreshTask.ContinueWith(
                t => _logger.LogError(t.Exception, "Background refresh of channel {Id} failed", id),
                TaskContinuationOptions.OnlyOnFaulted);

            return Accepted(ApiResult.Done("Channel refresh started"));
        }

        /// <summary>Tells whether a background refresh is running for a channel.</summary>
        /// <remarks>Kept for compatibility; <c>GET .../refresh/progress</c> gives the details.</remarks>
        [HttpGet("{id}/refresh")]
        [ProducesResponseType(typeof(ApiResult<bool>), StatusCodes.Status200OK)]
        public IActionResult RefreshStatus(string id) => OkResult(_files.isChannelRefreshing(id));

        /// <summary>Live progress of the channel's running refresh.</summary>
        /// <remarks>
        /// Answers <c>data: null</c> when no refresh is running. While one runs:
        /// <c>phase</c> is <c>searching</c> (paging Telegram, per-type counters
        /// in <c>filters</c>; <c>total</c> is what Telegram reports for the whole
        /// channel and an incremental scan stops early), then <c>indexing</c>
        /// (<c>indexed</c> of <c>newFiles</c> written), then briefly
        /// <c>done</c>. Poll it about once a second at most.
        /// </remarks>
        [HttpGet("{id}/refresh/progress")]
        [ProducesResponseType(typeof(ApiResult<ApiChannelRefreshProgressDto>), StatusCodes.Status200OK)]
        public IActionResult RefreshProgress(string id)
        {
            ChannelRefreshProgressSnapshot? progress = _files.getChannelRefreshProgress(id);
            return OkResult(progress == null ? null : ApiChannelRefreshProgressDto.From(progress));
        }

        /// <summary>Cancels the channel's running refresh.</summary>
        /// <remarks>
        /// The refresh stops after the Telegram page or insert batch in flight
        /// (usually well under a few seconds); until then
        /// <c>GET /api/v1/channels/{id}/refresh</c> still answers true. Files
        /// already written stay in the index, which remains consistent, and the
        /// result (<c>GET .../refresh/result</c>) reports <c>canceled: true</c>
        /// with the counts of what got in. 404 when nothing is running.
        /// </remarks>
        [HttpDelete("{id}/refresh")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status202Accepted)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public IActionResult CancelRefresh(string id)
        {
            if (!_files.cancelChannelRefresh(id))
                return NotFoundResult("No refresh is running for this channel");
            return Accepted(ApiResult.Done("Refresh cancellation requested"));
        }

        /// <summary>What the last finished refresh added, broken down by media type.</summary>
        /// <remarks>
        /// Poll <c>GET /api/v1/channels/{id}/refresh</c> until it answers false,
        /// then read this to find out what the scan actually indexed. Answers
        /// <c>data: null</c> when the channel has not been refreshed since the
        /// server started: the result is a report on this run, not history.
        /// </remarks>
        [HttpGet("{id}/refresh/result")]
        [ProducesResponseType(typeof(ApiResult<ApiChannelRefreshResultDto>), StatusCodes.Status200OK)]
        public IActionResult RefreshResult(string id)
        {
            ChannelRefreshResult? result = _files.getLastRefreshResult(id);
            return OkResult(result == null ? null : ApiChannelRefreshResultDto.From(result));
        }

        /// <summary>Reads the recent message history of a chat.</summary>
        /// <remarks>
        /// This hits Telegram directly and does not use the local index, so it
        /// also works for channels that have never been indexed.
        /// </remarks>
        /// <param name="id">Chat id.</param>
        /// <param name="limit">Messages to return (1-100).</param>
        /// <param name="offset">Messages to skip from the newest one.</param>
        /// <param name="onlyMedia">Return only messages carrying a file.</param>
        [HttpGet("{id}/messages")]
        [ProducesResponseType(typeof(ApiResult<List<ApiChatMessageDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Messages(
            long id,
            [FromQuery] int limit = 30,
            [FromQuery] int offset = 0,
            [FromQuery] bool onlyMedia = false)
        {
            if (limit < 1) limit = 1;
            if (limit > 100) limit = 100;

            try
            {
                var messages = await _telegram.getChatHistory(id, limit, offset);
                var items = (messages ?? new List<ChatMessages>())
                    .Where(m => m?.message != null)
                    .Select(ApiChatMessageDto.FromMessage)
                    .Where(m => !onlyMedia || m.HasMedia)
                    .ToList();
                return OkResult(items);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading messages of chat {Id}", id);
                return ErrorResult("Could not read the chat history", ex);
            }
        }

        /// <summary>Reads a part of the history of a chat: its end, or before, after or around a message.</summary>
        /// <remarks>
        /// For a message view that can start anywhere (a search result, a
        /// file): open it with <c>around</c> and go on with <c>before=oldestId</c>
        /// and <c>after=newestId</c>. Send one of the three at most; without any,
        /// the newest messages. Items come newest first.
        /// </remarks>
        /// <param name="id">Chat id.</param>
        /// <param name="before">Messages older than this id.</param>
        /// <param name="after">Messages newer than this id.</param>
        /// <param name="around">This message with the ones before and after it.</param>
        /// <param name="limit">Messages to return (1-100).</param>
        /// <param name="topicId">In a group with topics, only this topic.</param>
        [HttpGet("{id}/messages/window")]
        [ProducesResponseType(typeof(ApiResult<ApiChatWindowDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> MessagesWindow(
            long id,
            [FromQuery] int? before = null,
            [FromQuery] int? after = null,
            [FromQuery] int? around = null,
            [FromQuery] int limit = 50,
            [FromQuery] int? topicId = null)
        {
            if (new[] { before, after, around }.Count(v => v != null) > 1)
                return BadRequestResult("Send only one of before, after and around");
            if (topicId <= 0) return BadRequestResult("The topic id must be positive");
            var window = new ChatWindow(before, after, around, Math.Clamp(limit, 1, 100));
            return await ReadMessages(id, async () => ApiChatWindowDto.From(window, await _telegram.getChatWindow(id, window, topicId)));
        }

        /// <summary>Searches the messages of a chat on Telegram, by text and/or kind.</summary>
        /// <remarks>
        /// Covers the whole chat, also the messages that were never indexed or
        /// loaded. Newest first; go on with <c>offsetId=nextOffsetId</c>.
        /// </remarks>
        /// <param name="id">Chat id.</param>
        /// <param name="q">Text to look for (words of the message or of the file name).</param>
        /// <param name="kind"><c>media</c> (photos and videos), <c>photos</c>, <c>videos</c>, <c>documents</c>, <c>audio</c>, <c>voice</c>, <c>gifs</c> or <c>links</c>.</param>
        /// <param name="offsetId">Only messages older than this id.</param>
        /// <param name="limit">Messages to return (1-100).</param>
        /// <param name="topicId">In a group with topics, only this topic.</param>
        [HttpGet("{id}/messages/search")]
        [ProducesResponseType(typeof(ApiResult<ApiChatSearchDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> SearchMessages(
            long id,
            [FromQuery] string? q = null,
            [FromQuery] string? kind = null,
            [FromQuery] int offsetId = 0,
            [FromQuery] int limit = 50,
            [FromQuery] int? topicId = null)
        {
            if (topicId <= 0) return BadRequestResult("The topic id must be positive");
            ChatMessageKind? wanted = null;
            if (!string.IsNullOrWhiteSpace(kind))
            {
                if (!ChatMessageKinds.TryParse(kind, out var parsed))
                    return BadRequestResult($"Unknown kind '{kind}'");
                wanted = parsed;
            }
            var text = q?.Trim() ?? string.Empty;
            if (text.Length == 0 && wanted == null)
                return BadRequestResult("A text or a kind is required");

            offsetId = Math.Max(0, offsetId);
            return await ReadMessages(id, async () =>
                ApiChatSearchDto.From(await _telegram.searchChatMessages(id, text, wanted, offsetId, Math.Clamp(limit, 1, 100), topicId), offsetId));
        }

        /// <summary>How many messages of each kind a chat has (<c>photos</c>, <c>audio</c>...).</summary>
        /// <param name="id">Chat id.</param>
        /// <param name="topicId">In a group with topics, only this topic.</param>
        [HttpGet("{id}/messages/counts")]
        [ProducesResponseType(typeof(ApiResult<Dictionary<string, int>>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> MessageCounts(long id, [FromQuery] int? topicId = null)
        {
            if (topicId <= 0) return BadRequestResult("The topic id must be positive");
            return await ReadMessages(id, async () =>
                (await _telegram.countChatMessages(id, topicId)).ToDictionary(c => c.Key.ToKey(), c => c.Value));
        }

        /// <summary>The topics of a group with topics (<c>isForum</c>), pinned first, then by latest message.</summary>
        /// <remarks>
        /// Empty for any other chat. Pass a topic's <c>id</c> as <c>topicId</c>
        /// to the message endpoints to read only that topic. Topics hidden in
        /// Telegram (the "General" one can be) are left out.
        /// </remarks>
        /// <param name="id">Chat id.</param>
        [HttpGet("{id}/topics")]
        [ProducesResponseType(typeof(ApiResult<List<ApiChatTopicDto>>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public Task<IActionResult> Topics(long id) => ReadMessages(id, async () =>
            (await _telegram.getChatTopics(id)).Where(t => !t.Hidden).Select(ApiChatTopicDto.From).ToList());

        private async Task<IActionResult> ReadMessages<T>(long id, Func<Task<T>> read)
        {
            try
            {
                return OkResult(await read());
            }
            catch (KeyNotFoundException)
            {
                return NotFoundResult("Channel not found", ApiErrorCodes.ChannelNotFound);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading messages of chat {Id}", id);
                return ErrorResult("Could not read the messages of the chat", ex);
            }
        }

        /// <summary>Returns the channel avatar as a PNG/JPEG image.</summary>
        [HttpGet("{id}/image")]
        [Produces("image/jpeg", "image/png", "application/json")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Image(long id)
        {
            try
            {
                var bytes = await _telegram.DownloadChannelPhoto(id);
                if (bytes == null || bytes.Length == 0)
                    return NotFoundResult("This channel has no avatar");
                return File(bytes, "image/jpeg");
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not download the avatar of channel {Id}", id);
                return NotFoundResult("This channel has no avatar");
            }
        }

        /// <summary>Returns the invitation link of a channel, generating one if needed.</summary>
        [HttpGet("{id}/invitation")]
        [ProducesResponseType(typeof(ApiResult<InvitationInfo>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Invitation(long id)
        {
            try
            {
                var info = await _telegram.getInvitationHash(id);
                if (info == null)
                    return NotFoundResult("No invitation link is available for this channel");
                return OkResult(info);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading the invitation of channel {Id}", id);
                return ErrorResult("Could not read the channel invitation", ex);
            }
        }

        /// <summary>Joins a channel using an invitation hash.</summary>
        /// <param name="hash">
        /// The part after <c>t.me/+</c> or <c>joinchat/</c> in the invitation link.
        /// </param>
        [HttpPost("join")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Join([FromQuery] string hash)
        {
            if (string.IsNullOrWhiteSpace(hash))
                return BadRequestResult("An invitation hash is required");

            try
            {
                await _telegram.joinChatInvitationHash(hash);
                return OkEmpty("Joined the channel");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error joining with hash {Hash}", hash);
                return ErrorResult("Could not join the channel", ex);
            }
        }

        private bool SafeIsOwner(long channelId)
        {
            try { return _telegram.isChannelOwner(channelId); }
            catch { return false; }
        }

        /// <summary>
        /// Ids of channels that own a local Mongo database (index). The
        /// TelegramService cache alone cannot answer this, so we ask the DB
        /// layer directly. Returns an empty set on failure so callers keep
        /// working (rows just miss the HasDatabase flag).
        /// </summary>
        private async Task<HashSet<long>> GetIndexedChannelIdsAsync()
        {
            try
            {
                var names = await _db.GetAllChannelDatabaseNames();
                var ids = new HashSet<long>();
                foreach (var name in names ?? new List<string>())
                {
                    if (long.TryParse(name, out var id)) ids.Add(id);
                }
                return ids;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not enumerate local channel databases; HasDatabase will not be populated");
                return new HashSet<long>();
            }
        }
    }
}

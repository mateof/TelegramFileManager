using Microsoft.AspNetCore.Mvc;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services.WebAuth;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;

namespace TelegramDownloader.Controllers.Api.V1
{
    /// <summary>
    /// Media library: movies and series identified from the channel indexes
    /// (Plex/Emby style), playback progress and manual corrections.
    ///
    /// Everything here is served from MongoDB, so it works without a Telegram
    /// session; only playing a file needs one. The catalogue endpoints answer
    /// <c>503 library_disabled</c> until the library is enabled in the settings
    /// and at least one metadata provider has an API key. Playback progress is
    /// always available.
    /// </summary>
    [Route("api/v1/library")]
    [Tags("Library")]
    public class LibraryController : ApiV1ControllerBase
    {
        private readonly LibraryService _library;
        private readonly LibraryScanService _scan;
        private readonly LibraryImageService _images;
        private readonly ILibraryDbService _db;
        private readonly ILogger<LibraryController> _logger;

        public LibraryController(LibraryService library, LibraryScanService scan, LibraryImageService images, ILibraryDbService db, ILogger<LibraryController> logger)
        {
            _library = library;
            _scan = scan;
            _images = images;
            _db = db;
            _logger = logger;
        }

        private IActionResult? Disabled() =>
            GeneralConfigStatic.config.LibraryEnabled ? null
                : UnavailableResult("The media library is disabled. Enable it and add a metadata provider key in the server settings.", ApiErrorCodes.LibraryDisabled);

        /// <summary>Folder paths of a channel, for the folder rules picker.</summary>
        /// <remarks>
        /// Every folder of the channel index as a normalised path
        /// (<c>/movies/</c>, <c>/series/drama/</c>...), sorted. These are the
        /// values <c>libraryFolderRules[].path</c> expects. Works even when the
        /// library is disabled, so rules can be prepared before enabling it.
        /// </remarks>
        [HttpGet("channel-folders")]
        [ProducesResponseType(typeof(ApiResult<List<string>>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> ChannelFolders([FromQuery] string channelId)
        {
            if (string.IsNullOrWhiteSpace(channelId))
                return BadRequestResult("channelId is required");
            try
            {
                return OkResult(await _db.GetChannelFolders(channelId.Trim()));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error listing the folders of channel {ChannelId}", channelId);
                return ErrorResult("Could not list the channel folders", ex);
            }
        }

        #region Catalogue

        /// <summary>Lists the movies and series of the library.</summary>
        /// <remarks>
        /// <c>kind</c>: <c>movie</c> or <c>series</c> (documentaries left out), or
        /// <c>documentary</c> (the movies and series that are documentaries).
        /// <c>sortBy</c> accepts <c>title</c> (default), <c>year</c>, <c>added</c>,
        /// <c>rating</c> and <c>lastPlayed</c>. <c>status=review</c> keeps only
        /// items that have a file whose identification deserves a look.
        /// <c>minYear</c>/<c>maxYear</c>, <c>minRating</c> (0-10), <c>maxRuntime</c>
        /// (minutes; per episode for series) and <c>watch</c> (<c>unwatched</c>,
        /// <c>inProgress</c>, <c>watched</c>) narrow the list, and so does
        /// <c>duplicates=true</c>: titles with two files or more for the same movie or episode.
        /// </remarks>
        [HttpGet("items")]
        [ProducesResponseType(typeof(ApiResult<List<ApiLibraryItemDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Items(
            [FromQuery] PagedQuery query,
            [FromQuery] string? kind = null,
            [FromQuery] string? search = null,
            [FromQuery] string? genre = null,
            [FromQuery] string? status = null,
            [FromQuery] bool includeHidden = false,
            [FromQuery] int? minYear = null,
            [FromQuery] int? maxYear = null,
            [FromQuery] double? minRating = null,
            [FromQuery] int? maxRuntime = null,
            [FromQuery] string? watch = null,
            [FromQuery] bool duplicates = false)
        {
            if (Disabled() is IActionResult r) return r;
            var filter = new LibraryItemsFilter
            {
                Kind = kind, Search = search, Genre = genre, Status = status, IncludeHidden = includeHidden,
                MinYear = minYear, MaxYear = maxYear, MinRating = minRating, MaxRuntime = maxRuntime, Watch = watch, Duplicates = duplicates
            };
            var items = await _library.ListItemsAsync(filter, query.SortBy, query.SortDescending, BaseUrl);
            var (page, info) = Paginate(items, query);
            return OkPaged(page, info);
        }

        /// <summary>A title picked at random, for "surprise me".</summary>
        /// <remarks>
        /// Takes the filters of <c>GET items</c>; <c>watch</c> defaults to
        /// <c>unwatched</c> (send <c>any</c> for every title). <c>exclude</c> is the
        /// id of the title picked before, so "another one" gives another one.
        /// Answers <c>404</c> when no title passes the filters.
        /// </remarks>
        [HttpGet("random")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryItemDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Random(
            [FromQuery] string? kind = null,
            [FromQuery] string? genre = null,
            [FromQuery] bool includeHidden = false,
            [FromQuery] int? minYear = null,
            [FromQuery] int? maxYear = null,
            [FromQuery] double? minRating = null,
            [FromQuery] int? maxRuntime = null,
            [FromQuery] string? watch = LibraryWatchFilter.Unwatched,
            [FromQuery] string? exclude = null,
            [FromQuery] bool duplicates = false)
        {
            if (Disabled() is IActionResult r) return r;
            var filter = new LibraryItemsFilter
            {
                Kind = kind, Genre = genre, IncludeHidden = includeHidden,
                MinYear = minYear, MaxYear = maxYear, MinRating = minRating, MaxRuntime = maxRuntime, Watch = watch, Duplicates = duplicates
            };
            var item = await _library.RandomAsync(filter, BaseUrl, exclude);
            return item == null ? NotFoundResult("No title passes the filters") : OkResult(item);
        }

        /// <summary>The next episode of each series being followed (a watched episode, nothing in progress), most recently watched first.</summary>
        [HttpGet("up-next")]
        [ProducesResponseType(typeof(ApiResult<List<ApiLibraryFileDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> UpNext([FromQuery] int limit = 30, [FromQuery] bool includeHidden = false)
        {
            if (Disabled() is IActionResult r) return r;
            return OkResult(await _library.UpNextAsync(BaseUrl, Math.Clamp(limit, 1, 200), includeHidden));
        }

        /// <summary>A person of the cast or the crew and the titles of the library they are in.</summary>
        /// <remarks>
        /// <c>personId</c> is the TMDB id of the credits of an item. The biography,
        /// dates and place of birth come from TMDB (cached for a week); without
        /// TMDB only the name, the photo and the titles are known.
        /// </remarks>
        [HttpGet("people/{personId}")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryPersonDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Person(string personId, [FromQuery] bool includeHidden = false, CancellationToken ct = default)
        {
            if (Disabled() is IActionResult r) return r;
            if (!personId.All(char.IsAsciiDigit)) return BadRequestResult("personId must be a TMDB person id");
            var dto = await _library.PersonAsync(personId, BaseUrl, includeHidden, ct);
            return dto == null ? NotFoundResult("Person not found") : OkResult(dto);
        }

        /// <summary>A collection (saga): every movie of it, each with the library title when there is one.</summary>
        /// <remarks>The list of movies comes from TMDB (cached for a week); without TMDB only the owned ones are listed.</remarks>
        /// <summary>The sagas of the library: TMDB collections with at least one of their movies in it, by name.</summary>
        [HttpGet("collections")]
        [ProducesResponseType(typeof(ApiResult<List<ApiLibrarySagaDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Sagas([FromQuery] bool includeHidden = false)
        {
            if (Disabled() is IActionResult r) return r;
            return OkResult(await _library.SagasAsync(BaseUrl, includeHidden));
        }

        [HttpGet("collections/{collectionId}")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryCollectionDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Collection(string collectionId, [FromQuery] bool includeHidden = false, CancellationToken ct = default)
        {
            if (Disabled() is IActionResult r) return r;
            if (!collectionId.All(char.IsAsciiDigit)) return BadRequestResult("collectionId must be a TMDB collection id");
            var dto = await _library.CollectionAsync(collectionId, BaseUrl, includeHidden, ct);
            return dto == null ? NotFoundResult("Collection not found") : OkResult(dto);
        }

        /// <summary>One item with its files (movies) or seasons and episodes (series), each with its watch state.</summary>
        [HttpGet("items/{id}")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryItemDetailDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Item(string id)
        {
            var dto = await _library.GetItemDetailAsync(id, BaseUrl);
            return dto == null ? NotFoundResult("Item not found") : OkResult(dto);
        }

        /// <summary>Files with playback in progress, most recent first. Includes files that are not identified.</summary>
        [HttpGet("continue")]
        [ProducesResponseType(typeof(ApiResult<List<ApiLibraryFileDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Continue([FromQuery] int limit = 50, [FromQuery] bool includeHidden = false) =>
            OkResult(await _library.ContinueAsync(BaseUrl, Math.Clamp(limit, 1, 500), includeHidden));

        /// <summary>Recently added items.</summary>
        [HttpGet("recent")]
        [ProducesResponseType(typeof(ApiResult<List<ApiLibraryItemDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Recent([FromQuery] string? kind = null, [FromQuery] int limit = 30, [FromQuery] bool includeHidden = false)
        {
            if (Disabled() is IActionResult r) return r;
            return OkResult(await _library.RecentAsync(kind, Math.Clamp(limit, 1, 500), BaseUrl, includeHidden));
        }

        /// <summary>Genres present in the library, with item counts.</summary>
        [HttpGet("genres")]
        [ProducesResponseType(typeof(ApiResult<List<ApiLibraryGenreDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Genres([FromQuery] string? kind = null)
        {
            if (Disabled() is IActionResult r) return r;
            return OkResult(await _library.GenresAsync(kind));
        }

        /// <summary>Library configuration summary, counts and the state of the last scan. Works even when the library is disabled.</summary>
        [HttpGet("stats")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryStatsDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Stats() => OkResult(await _library.StatsAsync());

        /// <summary>Files known to the library, filtered by identification status. The review queue.</summary>
        /// <remarks>
        /// <c>status</c>: <c>matched</c>, <c>review</c>, <c>unmatched</c> or <c>ignored</c>.
        /// <c>kind</c>: <c>series</c> or <c>movie</c> (what the file was identified as, else what its
        /// name suggests). <c>search</c> looks in the file name, the title read from it and the folder.
        /// <c>rule</c>: path of a folder rule of <c>channelId</c>; keeps the files that
        /// rule decides (a deeper rule takes its own files). The counts of every value are in
        /// <c>GET files/facets</c>.
        /// </remarks>
        [HttpGet("files")]
        [ProducesResponseType(typeof(ApiResult<List<ApiLibraryFileDto>>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Files([FromQuery] PagedQuery query, [FromQuery] string? status = null, [FromQuery] long? channelId = null, [FromQuery] string? search = null,
            [FromQuery] string? kind = null, [FromQuery] string? rule = null)
        {
            if (Disabled() is IActionResult r) return r;
            if (!string.IsNullOrWhiteSpace(kind) && !LibraryKind.IsValid(kind))
                return BadRequestResult($"Unknown kind '{kind}'", detail: "Valid kinds: series, movie");
            if (!string.IsNullOrWhiteSpace(rule) && !channelId.HasValue)
                return BadRequestResult("rule needs the channelId of the rule");
            var files = await _library.FindFilesAsync(status, channelId, search, kind, rule);
            var (page, info) = Paginate(files, query);
            return OkPaged(await _library.DescribeFilesAsync(page.ToList(), BaseUrl), info);
        }

        /// <summary>The filters of <c>GET files</c> for a status (and search), with how many files each one keeps.</summary>
        /// <remarks>Takes the same <c>kind</c>, <c>channelId</c> and <c>rule</c>: each count applies the other filters, not its own.</remarks>
        [HttpGet("files/facets")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryFileFacetsDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> FileFacets([FromQuery] string? status = null, [FromQuery] string? search = null,
            [FromQuery] string? kind = null, [FromQuery] long? channelId = null, [FromQuery] string? rule = null)
        {
            if (Disabled() is IActionResult r) return r;
            if (!string.IsNullOrWhiteSpace(kind) && !LibraryKind.IsValid(kind))
                return BadRequestResult($"Unknown kind '{kind}'", detail: "Valid kinds: series, movie");
            if (!string.IsNullOrWhiteSpace(rule) && !channelId.HasValue)
                return BadRequestResult("rule needs the channelId of the rule");
            return OkResult(await _library.FileFacetsAsync(status, search, kind, channelId, rule));
        }

        /// <summary>One file as the library sees it (identification and watch state).</summary>
        [HttpGet("files/{channelId:long}/{fileId}")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryFileDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> File(long channelId, string fileId)
        {
            var dto = await _library.GetFileAsync(channelId, fileId, BaseUrl);
            return dto == null ? NotFoundResult("File not found in the library", ApiErrorCodes.FileNotFound) : OkResult(dto);
        }

        /// <summary>A poster, backdrop or still, cached on this server. <c>key</c> comes from the item DTOs.</summary>
        /// <remarks>
        /// The first request downloads the image from the provider (once, even
        /// when many clients ask at the same time) and stores it in
        /// <c>datauser/library/images</c>; later requests are served from disk.
        /// <c>size</c> is one of <c>w92 w154 w185 w300 w342 w500 w780 w1280
        /// original</c> (default <c>original</c>; only TMDB images have sizes).
        /// Images never change for a given URL: they are sent with
        /// <c>Cache-Control: private, max-age=31536000, immutable</c>, an
        /// <c>ETag</c> and <c>Last-Modified</c>, and conditional requests get
        /// <c>304</c>. Errors are <c>no-store</c>, so a provider hiccup is not
        /// remembered by the browser. Works with the web session cookie, so it
        /// can be used directly in <c>&lt;img src&gt;</c>.
        /// </remarks>
        [HttpGet("images/{key}")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status304NotModified)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Image(string key, [FromQuery] string? size = null, CancellationToken ct = default)
        {
            Response.Headers.CacheControl = "no-store";
            var url = LibraryImageService.Decode(key);
            if (url == null || !LibraryImageService.IsAllowed(url))
                return BadRequestResult("Unknown image");
            if (!LibraryImageService.TryNormalizeSize(size, out var normalized))
                return BadRequestResult($"Unknown size '{size}'", detail: "Valid sizes: " + string.Join(", ", LibraryImageService.Sizes));

            var image = await _images.GetAsync(url, normalized, ct);
            if (image == null)
                return NotFoundResult("The image is not available at the provider right now");

            Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            Response.Headers.XContentTypeOptions = "nosniff";
            return PhysicalFile(image.Path, image.ContentType, image.LastModified,
                new Microsoft.Net.Http.Headers.EntityTagHeaderValue(image.ETag));
        }

        #endregion

        #region Scan

        /// <summary>Starts a library scan in the background.</summary>
        /// <remarks>
        /// Incremental: files already identified are left alone unless
        /// <c>force</c> is set, and manual identifications are never touched.
        /// With <c>folders</c> it only looks at those folders and what is below
        /// them, of one or several channels.
        /// Poll <c>GET /api/v1/library/scan</c> for progress. Answers
        /// <c>409 already_running</c> while a scan is in progress.
        /// </remarks>
        [HttpPost("scan")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status202Accepted)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status409Conflict)]
        public IActionResult Scan([FromBody] LibraryScanRequest? request)
        {
            if (Disabled() is IActionResult r) return r;
            request ??= new LibraryScanRequest();
            string? error;
            bool started;
            if (request.Folders != null)
            {
                // An empty list must not become a scan of everything
                if (request.Folders.Count == 0 || request.Folders.Any(f => f == null || f.ChannelId == 0))
                    return BadRequestResult("folders needs at least one folder, each with its channelId");
                if (!string.IsNullOrWhiteSpace(request.ChannelId))
                    return BadRequestResult("Send channelId or folders, not both");
                started = _scan.Start(request.Folders.Select(f => new LibraryScanFolder { ChannelId = f.ChannelId, Path = f.Path }), request.Force, out error);
            }
            else
            {
                started = _scan.Start(request.ChannelId, request.Force, out error);
            }
            if (!started)
            {
                if (_scan.IsRunning) return ConflictResult(error ?? "A scan is already running", ApiErrorCodes.AlreadyRunning);
                return UnavailableResult(error ?? "The library cannot scan right now", ApiErrorCodes.LibraryDisabled);
            }
            return Accepted(ApiResult.Done("Library scan started"));
        }

        /// <summary>Tries name cleanup rules on a file name.</summary>
        /// <remarks>
        /// Cleans <c>name</c> with the given rules (the saved ones when omitted)
        /// and parses it as the scan would: which rules changed it, and the
        /// title, year, season and episode the library will look for. Works
        /// with the library disabled, so rules can be prepared first.
        /// </remarks>
        [HttpPost("name-cleanup/test")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryNameTestDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        public IActionResult TestNameCleanup([FromBody] LibraryNameTestRequest? request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Name)) return BadRequestResult("name is required");
            if (request.Rules?.Count > NameCleaner.MaxRules) return BadRequestResult($"At most {NameCleaner.MaxRules} name cleanup rules");
            var config = GeneralConfigStatic.config;
            var presets = request.Presets ?? config.LibraryCleanupPresets;
            var rules = request.Rules ?? config.LibraryCleanupRules ?? new List<LibraryCleanupRule>();
            var cleaner = NameCleaner.Create(presets, rules);

            var dto = new ApiLibraryNameTestDto();
            for (var i = 0; i < rules.Count; i++)
                if (rules[i] is { Enabled: true } rule && NameCleaner.Validate(rule) is string error)
                    dto.Errors.Add(new ApiLibraryNameStepDto { Rule = $"custom:{i + 1}", Result = error });

            var trace = cleaner.Run(MediaNameParser.StripExtension(request.Name));
            dto.Cleaned = trace.Result;
            dto.Steps = trace.Changes.Select(c => new ApiLibraryNameStepDto { Rule = c.Rule, Result = c.Result }).ToList();
            var parsed = MediaNameParser.Parse(request.Name, request.FolderPath, null, null, cleaner);
            dto.Title = parsed.Title;
            dto.Year = parsed.Year;
            dto.IsSeries = parsed.IsSeries;
            dto.Season = parsed.Season;
            dto.Episode = parsed.Episode;
            dto.EpisodeEnd = parsed.EpisodeEnd;
            dto.Source = parsed.Source;
            return OkResult(dto);
        }

        /// <summary>State of the current or last scan. Persisted, so it survives restarts.</summary>
        [HttpGet("scan")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryScanStateDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> ScanState() => OkResult(ApiLibraryScanStateDto.From(await _scan.GetStateAsync()));

        /// <summary>Cancels the running scan. What was already identified stays.</summary>
        [HttpDelete("scan")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public IActionResult CancelScan()
        {
            _scan.Cancel();
            return OkEmpty("Scan cancellation requested");
        }

        #endregion

        #region Manual identification

        /// <summary>Searches the enabled metadata providers, for picking the right title by hand.</summary>
        /// <remarks>Pass <c>q</c> (with optional <c>kind</c> and <c>year</c>) or an <c>imdbId</c> like <c>tt0111161</c>.</remarks>
        [HttpGet("providers/search")]
        [ProducesResponseType(typeof(ApiResult<List<ApiProviderCandidateDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> SearchProviders([FromQuery] string? q = null, [FromQuery] string? kind = null, [FromQuery] int? year = null,
            [FromQuery] string? imdbId = null, [FromQuery] string? provider = null, CancellationToken ct = default)
        {
            if (Disabled() is IActionResult r) return r;
            if (string.IsNullOrWhiteSpace(q) && string.IsNullOrWhiteSpace(imdbId))
                return BadRequestResult("q or imdbId is required");
            try
            {
                return OkResult(await _library.SearchProvidersAsync(q?.Trim(), kind, year, imdbId, provider, BaseUrl, ct));
            }
            catch (ProviderException ex)
            {
                return UnavailableResult(ex.Message);
            }
        }

        /// <summary>The metadata providers and how they are configured (keys are masked).</summary>
        [HttpGet("providers")]
        [ProducesResponseType(typeof(ApiResult<List<ApiLibraryProviderDto>>), StatusCodes.Status200OK)]
        public IActionResult Providers() =>
            OkResult(MetadataProviderRegistry.EffectiveConfigs(GeneralConfigStatic.config)
                .Select(c => ApiLibraryProviderDto.From(MetadataProviderRegistry.Describe(c.Id)!, c)).ToList());

        /// <summary>Assigns a file to a title by hand. The file is locked: rescans never change it.</summary>
        /// <remarks>For a series file <c>season</c> and <c>episode</c> are required.</remarks>
        [HttpPut("files/{channelId:long}/{fileId}/match")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryFileDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> MatchFile(long channelId, string fileId, [FromBody] LibraryMatchFileRequest request, CancellationToken ct)
        {
            if (Disabled() is IActionResult r) return r;
            if (request == null || string.IsNullOrWhiteSpace(request.Provider) || string.IsNullOrWhiteSpace(request.ProviderId))
                return BadRequestResult("provider and providerId are required");
            try
            {
                var (file, error) = await _library.MatchFileAsync(channelId, fileId, request, ct);
                if (file == null) return error == "file not found" ? NotFoundResult(error, ApiErrorCodes.FileNotFound) : BadRequestResult(error ?? "Could not match the file");
                return OkResult(await _library.GetFileAsync(channelId, fileId, BaseUrl), "File identified");
            }
            catch (ProviderException ex)
            {
                return UnavailableResult(ex.Message);
            }
        }

        /// <summary>Removes the identification of a file. It stays unidentified until matched by hand again.</summary>
        [HttpDelete("files/{channelId:long}/{fileId}/match")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryFileDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> UnmatchFile(long channelId, string fileId)
        {
            var file = await _library.UnmatchFileAsync(channelId, fileId);
            if (file == null) return NotFoundResult("File not found in the library", ApiErrorCodes.FileNotFound);
            return OkResult(await _library.GetFileAsync(channelId, fileId, BaseUrl), "Identification removed");
        }

        /// <summary>Keeps a file out of the library (trailers, extras, samples).</summary>
        [HttpPost("files/{channelId:long}/{fileId}/ignore")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryFileDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Ignore(long channelId, string fileId)
        {
            var file = await _library.SetIgnoredAsync(channelId, fileId, true);
            if (file == null) return NotFoundResult("File not found", ApiErrorCodes.FileNotFound);
            return OkResult(await _library.GetFileAsync(channelId, fileId, BaseUrl), "File ignored");
        }

        /// <summary>Puts an ignored file back; the next scan identifies it again.</summary>
        [HttpDelete("files/{channelId:long}/{fileId}/ignore")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryFileDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Unignore(long channelId, string fileId)
        {
            var file = await _library.SetIgnoredAsync(channelId, fileId, false);
            if (file == null) return NotFoundResult("File not found", ApiErrorCodes.FileNotFound);
            return OkResult(await _library.GetFileAsync(channelId, fileId, BaseUrl), "File restored");
        }

        /// <summary>Re-identifies a whole item: every file it has moves to the given provider title.</summary>
        /// <remarks>The typical fix for "it picked the other movie with the same name". The result is locked.</remarks>
        [HttpPut("items/{id}/identify")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryItemDetailDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Identify(string id, [FromBody] LibraryIdentifyItemRequest request, CancellationToken ct)
        {
            if (Disabled() is IActionResult r) return r;
            if (request == null || string.IsNullOrWhiteSpace(request.Provider) || string.IsNullOrWhiteSpace(request.ProviderId))
                return BadRequestResult("provider and providerId are required");
            try
            {
                var (item, error) = await _library.IdentifyItemAsync(id, request, ct);
                if (item == null) return error == "item not found" ? NotFoundResult(error) : BadRequestResult(error ?? "Could not identify the item");
                return OkResult(await _library.GetItemDetailAsync(item.Id, BaseUrl), "Item identified");
            }
            catch (ProviderException ex)
            {
                return UnavailableResult(ex.Message);
            }
        }

        /// <summary>The title assigned to a folder, and how many videos it has.</summary>
        [HttpGet("folders")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryFolderDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Folder([FromQuery] long channelId, [FromQuery] string? path)
        {
            if (Disabled() is IActionResult r) return r;
            if (channelId == 0 || string.IsNullOrWhiteSpace(path)) return BadRequestResult("channelId and path are required");
            return OkResult(await _library.GetFolderAsync(channelId, path));
        }

        /// <summary>Says that every video of a folder is an episode of one series.</summary>
        /// <remarks>
        /// Adds (or replaces) the folder rule and identifies the files of the
        /// folder in the background: now, or after the running scan. Seasons and
        /// episodes come from the file names and the subfolders; files added
        /// later are assigned by the next scan. Files identified by hand are
        /// left alone unless <c>includeLocked</c> is set.
        /// </remarks>
        [HttpPut("folders/series")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryFolderDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> AssignFolder([FromBody] LibraryAssignFolderRequest request, CancellationToken ct)
        {
            if (Disabled() is IActionResult r) return r;
            if (request == null || request.ChannelId == 0 || string.IsNullOrWhiteSpace(request.Path))
                return BadRequestResult("channelId and path are required");
            if (string.IsNullOrWhiteSpace(request.Provider) || string.IsNullOrWhiteSpace(request.ProviderId))
                return BadRequestResult("provider and providerId are required");
            try
            {
                var (folder, error) = await _library.AssignFolderAsync(request, ct);
                return folder == null ? BadRequestResult(error ?? "Could not assign the folder") : OkResult(folder, "Folder assigned");
            }
            catch (ProviderException ex)
            {
                return UnavailableResult(ex.Message);
            }
        }

        /// <summary>Removes the rule of a folder: its files are identified again, each by its name.</summary>
        [HttpDelete("folders/series")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> UnassignFolder([FromQuery] long channelId, [FromQuery] string? path)
        {
            if (Disabled() is IActionResult r) return r;
            if (channelId == 0 || string.IsNullOrWhiteSpace(path)) return BadRequestResult("channelId and path are required");
            return await _library.UnassignFolderAsync(channelId, path) ? OkEmpty("Folder rule removed") : NotFoundResult("The folder has no rule");
        }

        /// <summary>Sets the minimum age of a title by hand (it wins over the ratings of TMDB); <c>null</c> goes back to them.</summary>
        /// <remarks>Users with an age limit only see titles whose age is known and within it.</remarks>
        [HttpPut("items/{id}/age")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryItemDetailDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> SetItemAge(string id, [FromBody] LibraryItemAgeRequest request)
        {
            if (request?.Age is < 0 or > 21) return BadRequestResult("age must be between 0 and 21, or null");
            var item = await _db.GetItem(id);
            if (item == null) return NotFoundResult("Item not found");
            item.AgeOverride = request?.Age;
            await _db.UpsertItem(item);
            return OkResult(await _library.GetItemDetailAsync(id, BaseUrl), "Age saved");
        }

        /// <summary>Downloads the metadata of an item again (new poster, new episodes...).</summary>
        [HttpPost("items/{id}/refresh")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryItemDetailDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> RefreshItem(string id, CancellationToken ct)
        {
            if (Disabled() is IActionResult r) return r;
            try
            {
                var (item, error) = await _library.RefreshItemAsync(id, ct);
                if (item == null) return error == "item not found" ? NotFoundResult(error) : BadRequestResult(error ?? "Could not refresh the item");
                return OkResult(await _library.GetItemDetailAsync(item.Id, BaseUrl), "Metadata refreshed");
            }
            catch (ProviderException ex)
            {
                return UnavailableResult(ex.Message);
            }
        }

        #endregion

        #region Lists

        /// <summary>The lists of the user: "Mi lista" first (made the first time), its own lists and smart lists.</summary>
        /// <remarks>Each one with how many titles it has now and the posters of the first ones.</remarks>
        [HttpGet("lists")]
        [ProducesResponseType(typeof(ApiResult<List<ApiLibraryListDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Lists() => OkResult(await _library.ListsAsync(BaseUrl));

        /// <summary>A list with its titles (only those the user may see). <c>watchlist</c> is "Mi lista".</summary>
        [HttpGet("lists/{id}")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryListDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> List(string id)
        {
            var dto = await _library.ListAsync(id, BaseUrl);
            return dto == null ? NotFoundResult("List not found") : OkResult(dto);
        }

        /// <summary>Creates a list: <c>manual</c> (titles added by hand) or <c>smart</c> (a saved filter, always up to date).</summary>
        [HttpPost("lists")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryListDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> CreateList([FromBody] LibraryListCreateRequest request)
        {
            if (request == null) return BadRequestResult("Body required");
            var (list, error) = await _library.CreateListAsync(request);
            if (list == null) return BadRequestResult(error ?? "Invalid list");
            return OkResult(await _library.ListAsync(list.Id, BaseUrl), "List created");
        }

        /// <summary>Renames a list, changes its filter (smart lists) or whether watched movies leave it.</summary>
        [HttpPatch("lists/{id}")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryListDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> UpdateList(string id, [FromBody] LibraryListUpdateRequest request)
        {
            if (request == null) return BadRequestResult("Body required");
            var (list, error) = await _library.UpdateListAsync(id, request);
            if (error != null) return BadRequestResult(error);
            if (list == null) return NotFoundResult("List not found");
            return OkResult(await _library.ListAsync(list.Id, BaseUrl), "List saved");
        }

        /// <summary>Deletes a list ("Mi lista" cannot be deleted).</summary>
        [HttpDelete("lists/{id}")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> DeleteList(string id)
        {
            var error = await _library.DeleteListAsync(id);
            return error == null ? OkEmpty("List deleted") : error == "not found" ? NotFoundResult("List not found") : BadRequestResult(error);
        }

        /// <summary>Adds a title to a manual list (at the end). Adding it twice does nothing.</summary>
        [HttpPut("lists/{id}/items/{itemId}")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> AddToList(string id, string itemId)
        {
            var error = await _library.AddToListAsync(id, itemId);
            return error == null ? OkEmpty("Added") : error == "not found" ? NotFoundResult("List or item not found") : BadRequestResult(error);
        }

        /// <summary>Takes a title out of a list.</summary>
        [HttpDelete("lists/{id}/items/{itemId}")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> RemoveFromList(string id, string itemId)
        {
            var error = await _library.RemoveFromListAsync(id, itemId);
            return error == null ? OkEmpty("Removed") : NotFoundResult("List not found");
        }

        /// <summary>Orders the titles of a manual list: <c>{ "ids": [itemId, ...] }</c>.</summary>
        [HttpPut("lists/{id}/order")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> ReorderList(string id, [FromBody] LibraryOrderRequest request)
        {
            var error = await _library.ReorderListAsync(id, request?.Ids ?? new());
            return error == null ? OkEmpty("Order saved") : error == "not found" ? NotFoundResult("List not found") : BadRequestResult(error);
        }

        /// <summary>Orders the lists of the user: <c>{ "ids": [listId, ...] }</c> ("Mi lista" stays first).</summary>
        [HttpPut("lists/order")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> ReorderLists([FromBody] LibraryOrderRequest request)
        {
            await _library.ReorderListsAsync(request?.Ids ?? new());
            return OkEmpty("Order saved");
        }

        #endregion

        #region Watch state

        /// <summary>Playback progress of a file, or <c>data: null</c> when it was never played.</summary>
        [HttpGet("watch/{channelId:long}/{fileId}")]
        [ProducesResponseType(typeof(ApiResult<ApiWatchStateDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Watch(long channelId, string fileId)
        {
            var state = await _db.GetWatch(HttpContext.GetCurrentUser().Profile, channelId, fileId);
            return OkResult(state == null ? null : ApiWatchStateDto.From(state));
        }

        /// <summary>Saves the playback position of a file. Call it every few seconds while playing.</summary>
        /// <remarks>
        /// The file counts as watched once the position passes the configured
        /// threshold of the duration (92 % by default) or when <c>completed</c>
        /// is sent. Works for any indexed video, identified or not.
        /// </remarks>
        [HttpPut("watch/{channelId:long}/{fileId}")]
        [ProducesResponseType(typeof(ApiResult<ApiWatchStateDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> UpdateWatch(long channelId, string fileId, [FromBody] LibraryWatchUpdateRequest request)
        {
            if (request == null) return BadRequestResult("positionMs and durationMs are required");
            if (!await MayTouchFileAsync(channelId, fileId)) return NotFoundResult("File not found", ApiErrorCodes.FileNotFound);
            var state = await _library.UpdateWatchAsync(channelId, fileId, request);
            if (state == null) return NotFoundResult("File not found", ApiErrorCodes.FileNotFound);
            return OkResult(ApiWatchStateDto.From(state));
        }

        /// <summary>Forgets the progress of a file entirely.</summary>
        [HttpDelete("watch/{channelId:long}/{fileId}")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> DeleteWatch(long channelId, string fileId)
        {
            if (!await MayTouchFileAsync(channelId, fileId)) return NotFoundResult("File not found", ApiErrorCodes.FileNotFound);
            await _library.DeleteWatchAsync(channelId, fileId);
            return OkEmpty("Progress removed");
        }

        /// <summary>Marks a file as watched.</summary>
        [HttpPost("watch/{channelId:long}/{fileId}/watched")]
        [ProducesResponseType(typeof(ApiResult<ApiWatchStateDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> MarkWatched(long channelId, string fileId)
        {
            if (!await MayTouchFileAsync(channelId, fileId)) return NotFoundResult("File not found", ApiErrorCodes.FileNotFound);
            var state = await _library.SetWatchedAsync(channelId, fileId, true);
            if (state == null) return NotFoundResult("File not found", ApiErrorCodes.FileNotFound);
            return OkResult(ApiWatchStateDto.From(state), "Marked as watched");
        }

        /// <summary>Marks a file as not watched and resets its position.</summary>
        [HttpDelete("watch/{channelId:long}/{fileId}/watched")]
        [ProducesResponseType(typeof(ApiResult<ApiWatchStateDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> MarkUnwatched(long channelId, string fileId)
        {
            if (!await MayTouchFileAsync(channelId, fileId)) return NotFoundResult("File not found", ApiErrorCodes.FileNotFound);
            var state = await _library.SetWatchedAsync(channelId, fileId, false);
            if (state == null) return NotFoundResult("File not found", ApiErrorCodes.FileNotFound);
            return OkResult(ApiWatchStateDto.From(state), "Marked as not watched");
        }

        /// <summary>Marks a whole movie or series (or one season) as watched.</summary>
        [HttpPost("items/{id}/watched")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryItemDetailDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> MarkItemWatched(string id, [FromBody] LibraryItemWatchedRequest? request)
        {
            var item = await _db.GetItem(id);
            if (item == null || !_library.CanSee(item)) return NotFoundResult("Item not found");
            await _library.SetItemWatchedAsync(item, request?.Season, true);
            return OkResult(await _library.GetItemDetailAsync(id, BaseUrl), "Marked as watched");
        }

        /// <summary>Marks a whole movie or series (or one season) as not watched.</summary>
        [HttpDelete("items/{id}/watched")]
        [ProducesResponseType(typeof(ApiResult<ApiLibraryItemDetailDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> MarkItemUnwatched(string id, [FromQuery] int? season = null)
        {
            var item = await _db.GetItem(id);
            if (item == null || !_library.CanSee(item)) return NotFoundResult("Item not found");
            await _library.SetItemWatchedAsync(item, season, false);
            return OkResult(await _library.GetItemDetailAsync(id, BaseUrl), "Marked as not watched");
        }

        /// <summary>A user saves progress only for files it may play: those of its channels and of the titles it sees.</summary>
        private async Task<bool> MayTouchFileAsync(long channelId, string fileId)
        {
            var user = HttpContext.GetCurrentUser();
            if (user.MayBrowseChannel(channelId)) return true;
            return await _library.CanSeeFileAsync(channelId, fileId);
        }

        /// <summary>Files watched to the end, most recent first.</summary>
        [HttpGet("watch/history")]
        [ProducesResponseType(typeof(ApiResult<List<ApiLibraryFileDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> History([FromQuery] int limit = 100, [FromQuery] bool includeHidden = false) =>
            OkResult(await _library.HistoryAsync(BaseUrl, Math.Clamp(limit, 1, 500), includeHidden));

        #endregion
    }
}

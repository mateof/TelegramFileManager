using Microsoft.AspNetCore.Mvc;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services.Audiobooks;
using TelegramDownloader.Services.Library;

namespace TelegramDownloader.Controllers.Api.V1
{
    /// <summary>
    /// Audiobooks found in the channel indexes: folders of audio files (or
    /// <c>.m4b</c> files) under audiobook folders, identified with book
    /// providers (iTunes, Google Books, Open Library, Audible), with their
    /// chapters, listening progress and bookmarks.
    ///
    /// <para>
    /// A book is an audiobook folder ("Audiolibros/Autor/Título/"), with its disc
    /// folders, or an audio file right in an audiobook folder; <c>.m4b</c> files
    /// are books wherever they are. Folders are marked as audiobook folders by
    /// their name or by a folder rule of kind <c>audiobook</c> in the library
    /// settings. The scan reads only the index, the provider APIs and, for the
    /// durations and embedded chapters, Telegram (a few pieces of the files).
    /// </para>
    /// <para>
    /// Positions are on the book timeline: every track one after the other.
    /// A track starts at <c>tracks[i].startMs</c>. The catalogue answers
    /// <c>503 audiobooks_disabled</c> until audiobooks are enabled in the
    /// settings; progress and bookmarks always work.
    /// </para>
    /// </summary>
    [Route("api/v1/audiobooks")]
    [Tags("Audiobooks")]
    public class AudiobooksController : ApiV1ControllerBase
    {
        private readonly AudiobookService _books;
        private readonly AudiobookScanService _scan;
        private readonly ILogger<AudiobooksController> _logger;

        public AudiobooksController(AudiobookService books, AudiobookScanService scan, ILogger<AudiobooksController> logger)
        {
            _books = books;
            _scan = scan;
            _logger = logger;
        }

        private IActionResult? Disabled() =>
            GeneralConfigStatic.config.AudiobooksEnabled ? null
                : UnavailableResult("Audiobooks are disabled. Enable them in the server settings.", ApiErrorCodes.AudiobooksDisabled);

        #region Catalogue

        /// <summary>Lists the audiobooks.</summary>
        /// <remarks>
        /// <c>sortBy</c>: <c>title</c> (default), <c>author</c> (then series order), <c>series</c>,
        /// <c>added</c>, <c>lastPlayed</c>, <c>year</c>, <c>duration</c>.
        /// <c>status</c>: every book but the ignored ones by default; <c>identified</c>,
        /// <c>matched</c>, <c>review</c>, <c>unmatched</c>, <c>ignored</c> or <c>all</c>.
        /// <c>progress</c>: <c>inProgress</c>, <c>finished</c> or <c>notStarted</c>.
        /// </remarks>
        [HttpGet]
        [ProducesResponseType(typeof(ApiResult<List<ApiAudiobookDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> List(
            [FromQuery] PagedQuery query,
            [FromQuery] string? search = null,
            [FromQuery] string? author = null,
            [FromQuery] string? series = null,
            [FromQuery] string? narrator = null,
            [FromQuery] string? status = null,
            [FromQuery] string? progress = null,
            [FromQuery] bool includeHidden = false)
        {
            if (Disabled() is IActionResult r) return r;
            var books = await _books.ListAsync(search, author, series, narrator, status, progress, includeHidden, query.SortBy, query.SortDescending, BaseUrl);
            var (page, info) = Paginate(books, query);
            return OkPaged(page, info);
        }

        /// <summary>Books being listened to, the most recent first.</summary>
        [HttpGet("continue")]
        [ProducesResponseType(typeof(ApiResult<List<ApiAudiobookDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Continue([FromQuery] int limit = 20, [FromQuery] bool includeHidden = false) =>
            OkResult(await _books.ContinueAsync(Math.Clamp(limit, 1, 200), includeHidden, BaseUrl));

        /// <summary>Recently added books.</summary>
        [HttpGet("recent")]
        [ProducesResponseType(typeof(ApiResult<List<ApiAudiobookDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Recent([FromQuery] int limit = 30, [FromQuery] bool includeHidden = false)
        {
            if (Disabled() is IActionResult r) return r;
            return OkResult(await _books.RecentAsync(Math.Clamp(limit, 1, 200), includeHidden, BaseUrl));
        }

        /// <summary>Authors, with how many books each one has.</summary>
        [HttpGet("authors")]
        [ProducesResponseType(typeof(ApiResult<List<ApiAudiobookGroupDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Authors([FromQuery] bool includeHidden = false)
        {
            if (Disabled() is IActionResult r) return r;
            return OkResult(await _books.AuthorsAsync(includeHidden, BaseUrl));
        }

        /// <summary>Series, with their books in reading order.</summary>
        [HttpGet("series")]
        [ProducesResponseType(typeof(ApiResult<List<ApiAudiobookGroupDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Series([FromQuery] bool includeHidden = false)
        {
            if (Disabled() is IActionResult r) return r;
            return OkResult(await _books.SeriesAsync(includeHidden, BaseUrl));
        }

        /// <summary>One book with its tracks (and their URLs), chapters, bookmarks and progress.</summary>
        [HttpGet("{id}")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookDetailDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Get(string id)
        {
            var dto = await _books.GetAsync(id, BaseUrl);
            return dto == null ? NotFoundResult("Audiobook not found") : OkResult(dto);
        }

        #endregion

        #region Scan

        /// <summary>Starts an audiobook scan in the background.</summary>
        /// <remarks>
        /// Incremental: only new, changed and unidentified books are read and
        /// identified, unless <c>force</c>. Books identified by hand are never
        /// re-identified. Poll <c>GET /api/v1/audiobooks/scan</c>.
        /// </remarks>
        [HttpPost("scan")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status202Accepted)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status409Conflict)]
        public IActionResult Scan([FromBody] AudiobookScanRequest? request)
        {
            if (Disabled() is IActionResult r) return r;
            request ??= new AudiobookScanRequest();
            if (!_scan.Start(request.ChannelId, request.Force, out var error))
                return ConflictResult(error ?? "A scan is already running", ApiErrorCodes.AlreadyRunning);
            return Accepted(ApiResult.Done("Audiobook scan started"));
        }

        /// <summary>State of the current or last scan.</summary>
        [HttpGet("scan")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookScanStateDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> ScanState() => OkResult(ApiAudiobookScanStateDto.From(await _scan.GetStateAsync()));

        /// <summary>Cancels the running scan. What was already done stays.</summary>
        [HttpDelete("scan")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public IActionResult CancelScan()
        {
            _scan.Cancel();
            return OkEmpty("Scan cancellation requested");
        }

        #endregion

        #region Identification

        /// <summary>The book providers and how they are configured (keys masked).</summary>
        [HttpGet("providers")]
        [ProducesResponseType(typeof(ApiResult<List<ApiBookProviderDto>>), StatusCodes.Status200OK)]
        public IActionResult Providers() =>
            OkResult(BookProviderRegistry.EffectiveConfigs(GeneralConfigStatic.config).Select(ProviderDto).ToList());

        public static ApiBookProviderDto ProviderDto(LibraryProviderConfig pc)
        {
            var d = BookProviderRegistry.Describe(pc.Id)!;
            return new ApiBookProviderDto
            {
                Id = d.Id,
                Name = d.Name,
                Website = d.Website,
                KeyUrl = d.KeyUrl,
                RequiresKey = d.RequiresKey,
                Enabled = pc.Enabled,
                Priority = pc.Priority,
                ApiKey = AppConfigDto.MaskSecret(pc.ApiKey),
                ApiKeySet = !string.IsNullOrWhiteSpace(pc.ApiKey)
            };
        }

        /// <summary>Searches the enabled providers, to identify a book by hand.</summary>
        /// <remarks>
        /// With <c>bookId</c> and no <c>q</c>, searches what the book names say;
        /// results are scored (0-1) against the query and sorted best first.
        /// </remarks>
        [HttpGet("providers/search")]
        [ProducesResponseType(typeof(ApiResult<List<ApiBookCandidateDto>>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Search([FromQuery] string? q = null, [FromQuery] string? author = null, [FromQuery] string? provider = null,
            [FromQuery] string? bookId = null, CancellationToken ct = default)
        {
            if (Disabled() is IActionResult r) return r;
            if (string.IsNullOrWhiteSpace(q) && string.IsNullOrWhiteSpace(bookId))
                return BadRequestResult("q or bookId is required");
            return OkResult(await _books.SearchAsync(q, author, provider, bookId, BaseUrl, ct));
        }

        /// <summary>Identifies a book with a provider entry chosen by hand. Scans never change it again.</summary>
        [HttpPut("{id}/identify")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookDetailDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Identify(string id, [FromBody] AudiobookIdentifyRequest request, CancellationToken ct)
        {
            if (Disabled() is IActionResult r) return r;
            if (string.IsNullOrWhiteSpace(request?.Provider) || string.IsNullOrWhiteSpace(request.ProviderId))
                return BadRequestResult("provider and providerId are required");
            try
            {
                var book = await _books.IdentifyAsync(id, request.Provider.Trim(), request.ProviderId.Trim(), ct);
                return book == null ? NotFoundResult("Audiobook not found") : OkResult(await _books.GetAsync(id, BaseUrl));
            }
            catch (ProviderException ex)
            {
                return UnavailableResult(ex.Message);
            }
        }

        /// <summary>Forgets the identification: the next scan identifies the book again.</summary>
        [HttpDelete("{id}/identify")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookDetailDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Unidentify(string id)
        {
            var book = await _books.UnidentifyAsync(id);
            return book == null ? NotFoundResult("Audiobook not found") : OkResult(await _books.GetAsync(id, BaseUrl));
        }

        /// <summary>Leaves the book out of the catalogue (it stays under <c>status=ignored</c>).</summary>
        [HttpPost("{id}/ignore")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookDetailDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Ignore(string id)
        {
            var book = await _books.SetIgnoredAsync(id, true);
            return book == null ? NotFoundResult("Audiobook not found") : OkResult(await _books.GetAsync(id, BaseUrl));
        }

        /// <summary>Brings an ignored book back.</summary>
        [HttpDelete("{id}/ignore")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookDetailDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Unignore(string id)
        {
            var book = await _books.SetIgnoredAsync(id, false);
            return book == null ? NotFoundResult("Audiobook not found") : OkResult(await _books.GetAsync(id, BaseUrl));
        }

        /// <summary>Reads the files (durations, chapters) and the metadata again.</summary>
        [HttpPost("{id}/refresh")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookDetailDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Refresh(string id, CancellationToken ct)
        {
            if (Disabled() is IActionResult r) return r;
            try
            {
                var book = await _books.RefreshAsync(id, ct);
                return book == null ? NotFoundResult("Audiobook not found") : OkResult(await _books.GetAsync(id, BaseUrl));
            }
            catch (ProviderException ex)
            {
                return UnavailableResult(ex.Message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Could not refresh the audiobook {Id}", id);
                return ErrorResult("Could not refresh the audiobook", ex);
            }
        }

        #endregion

        #region Progress and bookmarks

        /// <summary>Listening progress of a book; <c>data: null</c> when it was never played.</summary>
        [HttpGet("{id}/progress")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookProgressDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetProgress(string id)
        {
            var dto = await _books.GetAsync(id, BaseUrl);
            return dto == null ? NotFoundResult("Audiobook not found") : OkResult(dto.Progress);
        }

        /// <summary>Saves the position on the book timeline (and the speed).</summary>
        /// <remarks>
        /// Players send it every few seconds while playing, on pause and when
        /// leaving. Without <c>finished</c>, a position within the last 30
        /// seconds marks the book as finished.
        /// </remarks>
        [HttpPut("{id}/progress")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookProgressDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> SetProgress(string id, [FromBody] AudiobookProgressRequest request)
        {
            if (request == null) return BadRequestResult("The body is required");
            var p = await _books.SetProgressAsync(id, request);
            return p == null ? NotFoundResult("Audiobook not found") : OkResult(ApiAudiobookProgressDto.From(p));
        }

        /// <summary>Back to the start (bookmarks stay).</summary>
        [HttpDelete("{id}/progress")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> ResetProgress(string id) =>
            await _books.ResetProgressAsync(id) ? OkEmpty("Progress reset") : NotFoundResult("Audiobook not found");

        /// <summary>Marks the book as finished.</summary>
        [HttpPost("{id}/finished")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookProgressDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Finished(string id)
        {
            var p = await _books.SetFinishedAsync(id, true);
            return p == null ? NotFoundResult("Audiobook not found") : OkResult(ApiAudiobookProgressDto.From(p));
        }

        /// <summary>Marks the book as not finished (back to the start).</summary>
        [HttpDelete("{id}/finished")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookProgressDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> NotFinished(string id)
        {
            var p = await _books.SetFinishedAsync(id, false);
            return p == null ? NotFoundResult("Audiobook not found") : OkResult(ApiAudiobookProgressDto.From(p));
        }

        /// <summary>Adds a bookmark at a position of the book timeline.</summary>
        [HttpPost("{id}/bookmarks")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookBookmarkDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> AddBookmark(string id, [FromBody] AudiobookBookmarkRequest request)
        {
            if (request == null) return BadRequestResult("The body is required");
            var b = await _books.AddBookmarkAsync(id, request);
            return b == null ? NotFoundResult("Audiobook not found")
                : OkResult(new ApiAudiobookBookmarkDto { Id = b.Id, PositionMs = b.PositionMs, Note = b.Note, CreatedAt = b.CreatedAt });
        }

        /// <summary>Changes the note of a bookmark.</summary>
        [HttpPatch("{id}/bookmarks/{bookmarkId}")]
        [ProducesResponseType(typeof(ApiResult<ApiAudiobookBookmarkDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> UpdateBookmark(string id, string bookmarkId, [FromBody] AudiobookBookmarkUpdateRequest request)
        {
            var b = await _books.UpdateBookmarkAsync(id, bookmarkId, request?.Note);
            return b == null ? NotFoundResult("Bookmark not found")
                : OkResult(new ApiAudiobookBookmarkDto { Id = b.Id, PositionMs = b.PositionMs, Note = b.Note, CreatedAt = b.CreatedAt });
        }

        [HttpDelete("{id}/bookmarks/{bookmarkId}")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> DeleteBookmark(string id, string bookmarkId) =>
            await _books.DeleteBookmarkAsync(id, bookmarkId) ? OkEmpty("Bookmark deleted") : NotFoundResult("Bookmark not found");

        #endregion
    }
}

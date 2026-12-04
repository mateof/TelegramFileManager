using Microsoft.AspNetCore.Mvc;
using TelegramDownloader.Data;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services.Archives;

namespace TelegramDownloader.Controllers.Api.V1
{
    /// <summary>
    /// Archives of the server's local files: list what one contains, extract
    /// it (zip, rar, 7z, tar, gz, bz2, xz, zst and multi-volume sets such as
    /// <c>.part1.rar</c> or <c>.7z.001</c>) and compress files into zip, 7z or
    /// tar.gz. Extractions and compressions run in the background one at a
    /// time; follow them on <c>/api/v1/archive-operations</c> or the
    /// <c>ArchiveProgress</c> message of <c>/hubs/events</c>.
    /// Capability <c>local.archives</c>.
    /// </summary>
    [Route("api/v1/local/archives")]
    [Tags("Local files")]
    public class ArchivesController : ApiV1ControllerBase
    {
        private readonly ArchiveOperationService _archives;
        private readonly ILogger<ArchivesController> _logger;

        public ArchivesController(ArchiveOperationService archives, ILogger<ArchivesController> logger)
        {
            _archives = archives;
            _logger = logger;
        }

        private static string Root => FileService.LOCALDIR;

        /// <summary>Formats this server can extract and create.</summary>
        [HttpGet("info")]
        [ProducesResponseType(typeof(ApiResult<ApiArchiveInfoDto>), StatusCodes.Status200OK)]
        public IActionResult Info() => OkResult(ApiArchiveInfoDto.Current());

        /// <summary>Lists what an archive contains, without extracting it.</summary>
        /// <remarks>
        /// Works with any volume of a multi-volume set. 400 with code
        /// <c>password_required</c> / <c>wrong_password</c> when the names are
        /// encrypted too, <c>missing_volume</c>, <c>unsupported</c> or <c>corrupt</c>.
        /// A POST so the password does not end up in URLs and logs.
        /// </remarks>
        [HttpPost("entries")]
        [ProducesResponseType(typeof(ApiResult<ApiArchiveListingDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public IActionResult Entries([FromBody] ArchiveEntriesRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Path))
                return BadRequestResult("The archive path is required");
            if (!ArchiveOperationService.TryResolveFolder(Root, request.Path, out var absolute, out var error))
                return BadRequestResult(error ?? "Invalid path");
            if (!System.IO.File.Exists(absolute))
                return NotFoundResult("The archive does not exist", ApiErrorCodes.FileNotFound);
            var set = ArchiveNames.SetOf(absolute);
            if (set == null)
                return BadRequestResult("Not an archive, or a format that is not supported", ArchiveErrorCodes.Unsupported);

            var volumes = ArchiveNames.VolumesIn(Path.GetDirectoryName(absolute)!, set);
            try
            {
                var listing = ArchiveExtractor.List(volumes, request.Password, Math.Clamp(request.MaxEntries ?? 2000, 1, 10000));
                return OkResult(ApiArchiveListingDto.From(listing));
            }
            catch (ArchiveOperationException ex)
            {
                return BadRequestResult(ex.Message, ex.Code);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not list the archive {Path}", request.Path);
                return ErrorResult("Could not read the archive", ex);
            }
        }

        /// <summary>Extracts an archive in the background.</summary>
        /// <remarks>
        /// Give any volume of a multi-volume set: the first one is found in the
        /// same folder. By default it extracts into a new folder named after the
        /// archive, next to it, and keeps both copies of files that already
        /// exist (<c>overwrite</c>: <c>rename</c>, <c>skip</c>, <c>overwrite</c>).
        /// <c>deleteArchive</c> removes every volume, only when nothing failed.
        ///
        /// Entries that would leave the destination (absolute paths,
        /// <c>..</c>) and links are not extracted; they are listed as failed
        /// items. The extraction stops before the disk is full
        /// (<c>not_enough_space</c>). 202 with the operation id.
        /// </remarks>
        [HttpPost("extract")]
        [ProducesResponseType(typeof(ApiResult<ArchiveOperationStartedDto>), StatusCodes.Status202Accepted)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public IActionResult Extract([FromBody] ExtractArchiveRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Path))
                return BadRequestResult("The archive path is required");
            if (!ArchiveOperationService.TryResolveFolder(Root, request.Path, out var absolute, out var error))
                return BadRequestResult(error ?? "Invalid path");
            if (!System.IO.File.Exists(absolute))
                return NotFoundResult("The archive does not exist", ApiErrorCodes.FileNotFound);
            if (!ArchiveNames.IsArchive(absolute))
                return BadRequestResult("Not an archive, or a format that is not supported", ArchiveErrorCodes.Unsupported);
            if (request.Destination != null && !ArchiveOperationService.TryResolveFolder(Root, request.Destination, out _, out error))
                return BadRequestResult(error ?? "Invalid destination");
            if (!TryOverwrite(request.Overwrite, out var overwrite))
                return BadRequestResult("overwrite must be rename, skip or overwrite");

            var operation = _archives.StartExtract(Root, request.Path, new ExtractRequestOptions
            {
                Destination = request.Destination,
                IntoFolder = request.IntoFolder,
                Overwrite = overwrite,
                Password = request.Password,
                DeleteArchive = request.DeleteArchive
            });
            return Accepted(ApiResult<ArchiveOperationStartedDto>.Ok(new ArchiveOperationStartedDto { OperationId = operation.Id }, "Extraction started"));
        }

        /// <summary>Compresses files and folders into one archive in the background.</summary>
        /// <remarks>
        /// The items must be in the same folder. The archive is written there
        /// (or in <c>destination</c>) as <c>name.zip</c>, <c>name.7z</c> or
        /// <c>name.tar.gz</c>, with " (1)" when the name is taken. <c>7z</c>
        /// needs 7-Zip on the server (<c>sevenZipAvailable</c> of <c>info</c>).
        /// Links are not added. 202 with the operation id.
        /// </remarks>
        [HttpPost("compress")]
        [ProducesResponseType(typeof(ApiResult<ArchiveOperationStartedDto>), StatusCodes.Status202Accepted)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        public IActionResult Compress([FromBody] CompressRequest request)
        {
            if (request == null || request.Paths == null || request.Paths.Count == 0)
                return BadRequestResult("At least one path is required");
            if (!CompressFormats.IsKnown(request.Format))
                return BadRequestResult("format must be zip, 7z or tar.gz");
            if (request.Format == CompressFormats.SevenZip && !SevenZipTool.Available)
                return BadRequestResult("7-Zip is not installed on the server", ArchiveErrorCodes.ToolMissing);
            if (!CompressLevels.IsKnown(request.Level))
                return BadRequestResult("level must be fastest, normal or maximum");

            string? parent = null;
            foreach (var path in request.Paths)
            {
                if (!ArchiveOperationService.TryResolveFolder(Root, path, out var absolute, out var error))
                    return BadRequestResult(error ?? "Invalid path");
                if (string.Equals(Path.TrimEndingDirectorySeparator(absolute), Path.TrimEndingDirectorySeparator(Path.GetFullPath(Root)), StringComparison.OrdinalIgnoreCase))
                    return BadRequestResult("The local root cannot be compressed");
                if (!System.IO.File.Exists(absolute) && !Directory.Exists(absolute))
                    return NotFoundResult($"{path} does not exist", ApiErrorCodes.FileNotFound);
                var folder = Path.GetDirectoryName(absolute);
                if (parent != null && !string.Equals(parent, folder, StringComparison.OrdinalIgnoreCase))
                    return BadRequestResult("The items must be in the same folder");
                parent = folder;
            }
            if (request.Destination != null && !ArchiveOperationService.TryResolveFolder(Root, request.Destination, out _, out var destError))
                return BadRequestResult(destError ?? "Invalid destination");

            var operation = _archives.StartCompress(Root, request.Paths, new CompressRequestOptions
            {
                Destination = request.Destination,
                Name = request.Name,
                Format = request.Format,
                Level = request.Level
            });
            return Accepted(ApiResult<ArchiveOperationStartedDto>.Ok(new ArchiveOperationStartedDto { OperationId = operation.Id }, "Compression started"));
        }

        private static bool TryOverwrite(string? value, out OverwriteMode mode)
        {
            switch ((value ?? "rename").Trim().ToLowerInvariant())
            {
                case "rename": mode = OverwriteMode.Rename; return true;
                case "skip": mode = OverwriteMode.Skip; return true;
                case "overwrite": mode = OverwriteMode.Overwrite; return true;
                default: mode = OverwriteMode.Rename; return false;
            }
        }
    }

    /// <summary>
    /// Running and recent extractions and compressions (started by
    /// <c>/api/v1/local/archives/extract|compress</c> or by "extract when the
    /// download finishes"). Also pushed as <c>ArchiveProgress</c> on
    /// <c>/hubs/events</c> (at most 4 per second per operation, plus one when
    /// it ends). Finished operations stay readable for 30 minutes.
    /// </summary>
    [Route("api/v1/archive-operations")]
    [Tags("Local files")]
    public class ArchiveOperationsController : ApiV1ControllerBase
    {
        private readonly ArchiveOperationRegistry _registry;

        public ArchiveOperationsController(ArchiveOperationRegistry registry)
        {
            _registry = registry;
        }

        /// <summary>Queued and running operations first, then the recent ones.</summary>
        [HttpGet]
        [ProducesResponseType(typeof(ApiResult<List<ApiArchiveOperationDto>>), StatusCodes.Status200OK)]
        public IActionResult List() => OkResult(_registry.Snapshots().Select(ApiArchiveOperationDto.From).ToList());

        /// <summary>One operation.</summary>
        [HttpGet("{id}")]
        [ProducesResponseType(typeof(ApiResult<ApiArchiveOperationDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public IActionResult Get(string id)
        {
            var operation = _registry.Get(id);
            return operation == null ? NotFoundResult("Archive operation not found") : OkResult(ApiArchiveOperationDto.From(operation.Snapshot()));
        }

        /// <summary>Cancels a queued or running operation.</summary>
        /// <remarks>
        /// Files already extracted stay; a cancelled compression leaves no
        /// archive. 202 with the current state, 404 when unknown, 409 when it
        /// already finished.
        /// </remarks>
        [HttpPost("{id}/cancel")]
        [ProducesResponseType(typeof(ApiResult<ApiArchiveOperationDto>), StatusCodes.Status202Accepted)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status409Conflict)]
        public IActionResult Cancel(string id)
        {
            switch (_registry.TryCancel(id))
            {
                case ArchiveCancelResult.NotFound:
                    return NotFoundResult("Archive operation not found");
                case ArchiveCancelResult.AlreadyFinished:
                    return ConflictResult("The archive operation already finished");
                default:
                    var operation = _registry.Get(id);
                    return Accepted(ApiResult<ApiArchiveOperationDto?>.Ok(
                        operation == null ? null : ApiArchiveOperationDto.From(operation.Snapshot()), "Cancellation requested"));
            }
        }
    }
}

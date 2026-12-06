using TelegramDownloader.Services.Archives;

namespace TelegramDownloader.Models.Api
{
    /// <summary>What this server can do with archives (<c>GET /api/v1/local/archives/info</c>).</summary>
    public class ApiArchiveInfoDto
    {
        /// <summary>Formats that can be extracted (multi-volume sets included).</summary>
        public List<string> ExtractFormats { get; set; } = new();

        /// <summary>Formats that can be created: <c>zip</c>, <c>tar.gz</c>, and <c>7z</c> when 7-Zip is installed.</summary>
        public List<string> CreateFormats { get; set; } = new();

        /// <summary>7-Zip is installed (creates .7z).</summary>
        public bool SevenZipAvailable { get; set; }

        /// <summary>Compression levels accepted by <c>compress</c>.</summary>
        public List<string> Levels { get; set; } = new() { CompressLevels.Fastest, CompressLevels.Normal, CompressLevels.Maximum };

        public static ApiArchiveInfoDto Current() => new()
        {
            ExtractFormats = ArchiveNames.ExtractFormats.ToList(),
            CreateFormats = CompressFormats.Available.ToList(),
            SevenZipAvailable = SevenZipTool.Available
        };
    }

    /// <summary>Body of <c>POST /api/v1/local/archives/entries</c>.</summary>
    public class ArchiveEntriesRequest
    {
        /// <summary>Archive (any volume of a set), relative to the local root.</summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>Password, for archives whose names are encrypted too.</summary>
        public string? Password { get; set; }

        /// <summary>Maximum entries returned (default 2000, max 10000); the totals count them all.</summary>
        public int? MaxEntries { get; set; }
    }

    /// <summary>An entry of an archive.</summary>
    public class ApiArchiveEntryDto
    {
        public string Path { get; set; } = string.Empty;
        public bool IsDirectory { get; set; }
        public long Size { get; set; }
        public long CompressedSize { get; set; }
        public DateTime? Modified { get; set; }
        public bool IsEncrypted { get; set; }
    }

    /// <summary>What an archive contains, without extracting it.</summary>
    public class ApiArchiveListingDto
    {
        /// <summary><c>zip</c>, <c>rar</c>, <c>7z</c>, <c>tar.gz</c>...</summary>
        public string Format { get; set; } = string.Empty;
        public int VolumeCount { get; set; }
        public bool IsEncrypted { get; set; }
        public bool IsSolid { get; set; }
        public int FileCount { get; set; }
        public int FolderCount { get; set; }

        /// <summary>Size once extracted.</summary>
        public long TotalSize { get; set; }
        public List<ApiArchiveEntryDto> Entries { get; set; } = new();

        /// <summary>More entries than returned.</summary>
        public bool Truncated { get; set; }

        public static ApiArchiveListingDto From(ArchiveListing listing) => new()
        {
            Format = listing.Format,
            VolumeCount = listing.VolumeCount,
            IsEncrypted = listing.IsEncrypted,
            IsSolid = listing.IsSolid,
            FileCount = listing.FileCount,
            FolderCount = listing.FolderCount,
            TotalSize = listing.TotalSize,
            Truncated = listing.Truncated,
            Entries = listing.Entries.Select(e => new ApiArchiveEntryDto
            {
                Path = e.Path,
                IsDirectory = e.IsDirectory,
                Size = e.Size,
                CompressedSize = e.CompressedSize,
                Modified = e.Modified,
                IsEncrypted = e.IsEncrypted
            }).ToList()
        };
    }

    /// <summary>Body of <c>POST /api/v1/local/archives/extract</c>.</summary>
    public class ExtractArchiveRequest
    {
        /// <summary>Archive (any volume of a multi-volume set), relative to the local root.</summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>Folder to extract into, relative to the local root. Default: the folder of the archive.</summary>
        public string? Destination { get; set; }

        /// <summary>Extract into a new folder named after the archive (default true).</summary>
        public bool IntoFolder { get; set; } = true;

        /// <summary>Existing files: <c>rename</c> (default, keeps both), <c>skip</c> or <c>overwrite</c>.</summary>
        public string Overwrite { get; set; } = "rename";

        public string? Password { get; set; }

        /// <summary>Delete the archive (every volume) after a complete extraction.</summary>
        public bool DeleteArchive { get; set; }
    }

    /// <summary>Body of <c>POST /api/v1/local/archives/compress</c>.</summary>
    public class CompressRequest
    {
        /// <summary>Files and folders of one folder, relative to the local root.</summary>
        public List<string> Paths { get; set; } = new();

        /// <summary>Folder the archive is written to. Default: the folder of the selection.</summary>
        public string? Destination { get; set; }

        /// <summary>Archive name without extension. Default: the item's name, or the folder's for several items.</summary>
        public string? Name { get; set; }

        /// <summary><c>zip</c> (default), <c>7z</c> or <c>tar.gz</c> (see <c>createFormats</c>).</summary>
        public string Format { get; set; } = CompressFormats.Zip;

        /// <summary><c>fastest</c>, <c>normal</c> (default) or <c>maximum</c>.</summary>
        public string Level { get; set; } = CompressLevels.Normal;
    }

    /// <summary>Answer of the endpoints that start an extraction or a compression.</summary>
    public class ArchiveOperationStartedDto
    {
        /// <summary>Read it with <c>GET /api/v1/archive-operations/{operationId}</c>; correlates the <c>ArchiveProgress</c> messages.</summary>
        public string OperationId { get; set; } = string.Empty;
    }

    /// <summary>An entry an archive operation could not process.</summary>
    public class ApiArchiveFailureDto
    {
        public string Path { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
    }

    /// <summary>
    /// An extraction or compression (<c>GET /api/v1/archive-operations/{id}</c>
    /// and the <c>ArchiveProgress</c> message of <c>/hubs/events</c>).
    /// </summary>
    public class ApiArchiveOperationDto
    {
        public string Id { get; set; } = string.Empty;

        /// <summary><c>extract</c> or <c>compress</c>.</summary>
        public string Kind { get; set; } = ArchiveKinds.Extract;

        /// <summary>Archive (extract) or selection (compress), relative to the local root.</summary>
        public string Source { get; set; } = string.Empty;

        /// <summary>Folder extracted into, or archive created, relative to the local root (once known).</summary>
        public string? Destination { get; set; }

        /// <summary>Started by "extract when the download finishes".</summary>
        public bool Automatic { get; set; }

        /// <summary><c>queued</c> → <c>preparing</c> → <c>working</c> → <c>done</c>, <c>failed</c> or <c>cancelled</c>.</summary>
        public string Phase { get; set; } = ArchivePhases.Queued;

        public int TotalFiles { get; set; }
        public long TotalBytes { get; set; }
        public int ProcessedFiles { get; set; }
        public long ProcessedBytes { get; set; }

        /// <summary>0-100 by bytes (files when there are no bytes).</summary>
        public int Progress { get; set; }
        public string? CurrentItem { get; set; }

        /// <summary>Entries that could not be processed (a <c>done</c> operation may have some).</summary>
        public int FailedCount { get; set; }
        public List<ApiArchiveFailureDto> Failed { get; set; } = new();

        /// <summary>The archive was deleted after the extraction.</summary>
        public bool ArchivesDeleted { get; set; }
        public bool CancelRequested { get; set; }
        public string? Error { get; set; }

        /// <summary>
        /// Why it failed: <c>password_required</c>, <c>wrong_password</c>,
        /// <c>not_enough_space</c>, <c>missing_volume</c>, <c>unsupported</c>,
        /// <c>corrupt</c>, <c>not_found</c>, <c>tool_missing</c>.
        /// </summary>
        public string? ErrorCode { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }

        public static ApiArchiveOperationDto From(ArchiveOperationSnapshot s) => new()
        {
            Id = s.Id,
            Kind = s.Kind,
            Source = s.Source,
            Destination = s.Destination,
            Automatic = s.Automatic,
            Phase = s.Phase,
            TotalFiles = s.TotalFiles,
            TotalBytes = s.TotalBytes,
            ProcessedFiles = s.ProcessedFiles,
            ProcessedBytes = s.ProcessedBytes,
            Progress = s.Phase == ArchivePhases.Done ? 100
                : s.TotalBytes > 0 ? (int)Math.Min(100, s.ProcessedBytes * 100 / s.TotalBytes)
                : s.TotalFiles > 0 ? Math.Min(100, s.ProcessedFiles * 100 / s.TotalFiles) : 0,
            CurrentItem = s.CurrentItem,
            FailedCount = s.FailedCount,
            Failed = s.Failed.Select(f => new ApiArchiveFailureDto { Path = f.Path, Reason = f.Reason }).ToList(),
            ArchivesDeleted = s.ArchivesDeleted,
            CancelRequested = s.CancelRequested,
            Error = s.Error,
            ErrorCode = s.ErrorCode,
            StartedAt = s.StartedAt,
            FinishedAt = s.FinishedAt
        };
    }
}

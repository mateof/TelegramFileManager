using TelegramDownloader.Models.Persistence;
using TelegramDownloader.Services;
using TelegramDownloader.Services.Transfers;

namespace TelegramDownloader.Models.Api
{
    /// <summary>Kind of transfer reported by the API and the SignalR hub.</summary>
    public static class TransferKind
    {
        public const string Download = "download";
        public const string Upload = "upload";
        /// <summary>A batch job that spawns individual downloads/uploads.</summary>
        public const string Task = "task";
    }

    /// <summary>
    /// A single running/queued/finished transfer. Shape is shared by the REST
    /// endpoints and by the <c>transfers</c> SignalR hub, so a client can render
    /// the same view from a snapshot or from a live event.
    /// </summary>
    public class TransferDto
    {
        /// <summary>Stable id of the transfer. Use it to pause/resume/cancel.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>One of <see cref="TransferKind"/>.</summary>
        public string Kind { get; set; } = TransferKind.Download;

        /// <summary>Operation label: <c>Download</c>, <c>Upload</c>, <c>Splitting</c>, <c>MD5 Calc</c>, <c>XxHash Calc</c>.</summary>
        public string Action { get; set; } = string.Empty;

        /// <summary><c>Error</c>, <c>Pending</c>, <c>Canceled</c>, <c>Paused</c>, <c>Completed</c> or <c>Working</c>.</summary>
        public string State { get; set; } = nameof(StateTask.Pending);

        /// <summary>True when the transfer sits in the queue instead of running.</summary>
        public bool IsQueued { get; set; }

        /// <summary>Whether <c>pause</c> works on it while it runs (and <c>retry</c> resumes it).</summary>
        public bool CanPause { get; set; }

        /// <summary>Whether <c>retry</c> works on it once cancelled or failed.</summary>
        public bool CanRetry { get; set; }

        public string Name { get; set; } = string.Empty;

        /// <summary>Destination path for downloads, source path for uploads.</summary>
        public string? Path { get; set; }

        public string? ChannelId { get; set; }
        public string? ChannelName { get; set; }

        public long Size { get; set; }
        public long Transmitted { get; set; }
        public string SizeText { get; set; } = "0 B";
        public string TransmittedText { get; set; } = "0 B";

        /// <summary>Completion percentage, 0-100.</summary>
        public int Progress { get; set; }

        public DateTime CreatedAt { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }

        // Batch-only fields
        /// <summary>Number of files in the batch (batch tasks only).</summary>
        public int? TotalItems { get; set; }
        /// <summary>Number of files already processed (batch tasks only).</summary>
        public int? ExecutedItems { get; set; }
        /// <summary>True when a batch task uploads, false when it downloads.</summary>
        public bool? IsUpload { get; set; }
        public string? FromPath { get; set; }
        public string? ToPath { get; set; }

        /// <summary>
        /// Current speed in bytes per second, measured over the last seconds
        /// (not the average since the start). Use it for the time left. Null
        /// when the server does not measure it for this kind of item.
        /// </summary>
        public long? BytesPerSecond { get; set; }

        /// <summary>
        /// Seconds left at the current speed, when it is running and moving.
        /// </summary>
        public long? SecondsLeft { get; set; }

        /// <summary>Connections the transfer uses right now (null until it starts transferring).</summary>
        public int? Connections { get; set; }

        /// <summary>
        /// Why it uses those connections: <c>multi</c>, <c>disabled</c>,
        /// <c>too-small</c>, <c>unavailable</c>, <c>fallback</c> or <c>not-supported</c>.
        /// </summary>
        public string? ConnectionsReason { get; set; }

        /// <summary>
        /// Set on the files a folder upload task is still going to send: the id
        /// of that task. They are not transfers yet: no action applies to them
        /// (cancel the task instead).
        /// </summary>
        public string? TaskId { get; set; }

        /// <summary>Batch tasks: files still waiting to be sent in this run.</summary>
        public int? PendingItems { get; set; }

        /// <summary>Batch tasks: bytes of the files still waiting.</summary>
        public long? PendingBytes { get; set; }

        /// <summary>Memory buffer of a playback: bytes it holds ahead of the player.</summary>
        public long? BufferAheadBytes { get; set; }

        /// <summary>Memory buffer of a playback: seconds of media it holds ahead of the player.</summary>
        public double? BufferAheadSeconds { get; set; }

        private static long? SecondsAt(long size, long transmitted, long speed) =>
            speed > 0 && size > transmitted ? (long)Math.Ceiling((size - transmitted) / (double)speed) : null;

        public static TransferDto FromDownload(DownloadModel m, bool isQueued = false) => new TransferDto
        {
            Id = m._internalId,
            Kind = TransferKind.Download,
            Action = m.action,
            State = DownloadState(m, isQueued).ToString(),
            IsQueued = isQueued,
            CanPause = m.CanRestart,
            CanRetry = m.CanRestart,
            Name = m.name ?? string.Empty,
            Path = m.path,
            ChannelId = m.PersistenceChannelId,
            ChannelName = m.channelName,
            Size = m._size,
            Transmitted = m._transmitted,
            SizeText = m._sizeString ?? HelperService.SizeSuffix(m._size),
            TransmittedText = m._transmittedString ?? HelperService.SizeSuffix(m._transmitted),
            Progress = m.progress,
            CreatedAt = m.creationDate,
            StartedAt = m.startDate == default ? null : m.startDate,
            EndedAt = m.endnDate == default ? null : m.endnDate
        }.WithLive(m.state == StateTask.Working && !isQueued, m.Rate.BytesPerSecond, m.Connections).WithBuffer(m.PlaybackBuffer);

        private TransferDto WithBuffer(Func<PlaybackBufferStatus>? status)
        {
            if (status == null)
                return this;
            var s = status();
            BufferAheadBytes = s.AheadBytes;
            BufferAheadSeconds = Math.Round(s.AheadSeconds, 1);
            // A buffer has no "time left": it follows the player.
            SecondsLeft = null;
            return this;
        }

        /// <summary>Speed, time left and connections of a running transfer.</summary>
        private TransferDto WithLive(bool running, long speed, TransferConnectionInfo? connections)
        {
            BytesPerSecond = running ? speed : 0;
            SecondsLeft = running ? SecondsAt(Size, Transmitted, speed) : null;
            Connections = connections?.Connections;
            ConnectionsReason = connections?.Reason;
            return this;
        }

        /// <summary>A download in the queue is not running, even if its model still says so after a pause.</summary>
        private static StateTask DownloadState(DownloadModel m, bool isQueued)
        {
            if (m.UserPaused && m.state is (StateTask.Working or StateTask.Pending))
                return StateTask.Paused;
            if (!isQueued || m.state != StateTask.Working)
                return m.state;
            return m.tis?.isPauseDownloads == true ? StateTask.Paused : StateTask.Pending;
        }

        public static TransferDto FromUpload(UploadModel m, bool isQueued = false) => new TransferDto
        {
            Id = m._internalId,
            Kind = TransferKind.Upload,
            Action = m.action,
            State = m.state.ToString(),
            IsQueued = isQueued,
            CanPause = m.CanPause,
            Name = m.name ?? string.Empty,
            Path = m.path,
            ChannelId = m.PersistenceChannelId,
            ChannelName = m.chatName,
            Size = m._size,
            Transmitted = m._transmitted,
            SizeText = m._sizeString ?? HelperService.SizeSuffix(m._size),
            TransmittedText = m._transmittedString ?? HelperService.SizeSuffix(m._transmitted),
            Progress = m.progress,
            CreatedAt = m.creationDate,
            StartedAt = m.startDate == default ? null : m.startDate,
            EndedAt = m.endnDate == default ? null : m.endnDate
        }.WithLive(m.state == StateTask.Working && !isQueued, m.Rate.BytesPerSecond, m.Connections);

        /// <summary>A file a folder upload is still going to send.</summary>
        public static TransferDto FromPlanned(InfoDownloadTaksModel task, PlannedUpload p) => new()
        {
            Id = $"{task._internalId}:pending:{p.LocalPath}",
            Kind = TransferKind.Upload,
            Action = "Upload",
            State = nameof(StateTask.Pending),
            IsQueued = true,
            CanPause = false,
            CanRetry = false,
            Name = p.Name,
            Path = p.LocalPath,
            ChannelId = task.channelId,
            Size = p.Size,
            SizeText = HelperService.SizeSuffix(p.Size),
            TransmittedText = HelperService.SizeSuffix(0),
            CreatedAt = task.creationDate,
            ToPath = p.TargetPath,
            TaskId = task._internalId
        };

        public static TransferDto FromBatch(InfoDownloadTaksModel m)
        {
            var dto = FromBatchCore(m);
            var pending = m.GetPlannedUploads(0);
            if (m.state == StateTask.Working)
            {
                // Bytes of the files done plus what the current files already
                // sent; the speed is the one of the files being sent now.
                var (inFlight, speed) = m.GetInFlight();
                dto.Transmitted = Math.Min(dto.Size, m.executedSize + inFlight);
                dto.TransmittedText = HelperService.SizeSuffix(dto.Transmitted);
                dto.BytesPerSecond = speed;
                dto.SecondsLeft = SecondsAt(dto.Size, dto.Transmitted, speed);
                dto.PendingItems = pending.Count;
                dto.PendingBytes = pending.Bytes;
            }
            return dto;
        }

        private static TransferDto FromBatchCore(InfoDownloadTaksModel m) => new()
        {
            Id = m._internalId,
            Kind = TransferKind.Task,
            Action = m.isUpload ? "Upload batch" : "Download batch",
            State = m.state.ToString(),
            IsQueued = m.state == StateTask.Pending,
            CanRetry = true,
            Name = m.isUpload ? (m.toPath ?? "batch") : (m.fromPath ?? "batch"),
            ChannelId = m.channelId,
            Size = m.totalSize,
            Transmitted = m.executedSize,
            SizeText = HelperService.SizeSuffix(m.totalSize),
            TransmittedText = HelperService.SizeSuffix(m.executedSize),
            Progress = m.progress,
            CreatedAt = m.creationDate,
            EndedAt = m.endnDate == default ? null : m.endnDate,
            TotalItems = m.total,
            ExecutedItems = m.executed,
            IsUpload = m.isUpload,
            FromPath = m.fromPath,
            ToPath = m.toPath
        };
    }

    /// <summary>
    /// Aggregate view of everything in flight. This is the payload of the
    /// <c>TransfersSnapshot</c> hub message and of <c>GET /api/v1/transfers</c>.
    /// </summary>
    public class TransfersSnapshotDto
    {
        public List<TransferDto> Downloads { get; set; } = new();
        public List<TransferDto> QueuedDownloads { get; set; } = new();
        public List<TransferDto> Uploads { get; set; } = new();
        public List<TransferDto> QueuedUploads { get; set; } = new();
        public List<TransferDto> Tasks { get; set; } = new();
        public TransferSummaryDto Summary { get; set; } = new();
    }

    /// <summary>
    /// Lightweight counters and current speeds. Pushed on its own as
    /// <c>TransferSummary</c> so clients can render a status bar cheaply.
    /// </summary>
    public class TransferSummaryDto
    {
        public int ActiveDownloads { get; set; }
        public int QueuedDownloads { get; set; }
        public int ActiveUploads { get; set; }
        public int QueuedUploads { get; set; }
        public int ActiveTasks { get; set; }
        public int TotalTasks { get; set; }

        /// <summary>Human readable download speed, e.g. <c>4.2 MB/s</c>.</summary>
        public string DownloadSpeed { get; set; } = "0 KB/s";

        /// <summary>Human readable upload speed.</summary>
        public string UploadSpeed { get; set; } = "0 KB/s";

        /// <summary>Bytes transferred during the last full second.</summary>
        public long DownloadBytesPerSecond { get; set; }
        public long UploadBytesPerSecond { get; set; }

        /// <summary>True when the download queue has been paused globally.</summary>
        public bool DownloadsPaused { get; set; }

        public bool IsWorking => ActiveDownloads > 0 || ActiveUploads > 0 || ActiveTasks > 0;
    }

    /// <summary>One sample of the speed history chart.</summary>
    public class SpeedPointDto
    {
        public DateTime Time { get; set; }
        public long BytesPerSecond { get; set; }
        public string SpeedText { get; set; } = "0 KB/s";
        public List<string> ActiveFiles { get; set; } = new();

        public static SpeedPointDto From(SpeedHistory h) => new()
        {
            Time = h.time,
            BytesPerSecond = h.speed,
            SpeedText = h.speedString ?? "0 KB/s",
            ActiveFiles = h.activeFiles ?? new List<string>()
        };
    }

    /// <summary>Download and upload speed history, used to draw charts.</summary>
    public class SpeedHistoryDto
    {
        public List<SpeedPointDto> Download { get; set; } = new();
        public List<SpeedPointDto> Upload { get; set; } = new();

        /// <summary>Seconds between samples.</summary>
        public int IntervalSeconds { get; set; } = TransactionInfoService.INTERVAL_SPEED_HISTORY_SECONDS;

        /// <summary>How long samples are retained, in seconds.</summary>
        public int WindowSeconds { get; set; } = TransactionInfoService.MAX_SPEED_HISTORY_SECONDS;
    }

    /// <summary>Body of <c>POST /api/v1/transfers/downloads</c>.</summary>
    public class StartDownloadRequest
    {
        /// <summary>Channel whose indexed files should be downloaded.</summary>
        public string ChannelId { get; set; } = string.Empty;

        /// <summary>Ids of the files/folders to download. Folders are pulled recursively.</summary>
        public List<string> FileIds { get; set; } = new();

        /// <summary>
        /// Destination folder relative to the server local root. Null keeps the
        /// original channel folder structure.
        /// </summary>
        public string? TargetPath { get; set; }

        /// <summary>Set when downloading from a shared collection instead of an owned channel.</summary>
        public string? SharedCollectionId { get; set; }

        /// <summary>
        /// What to do with the files already in the destination, one by one
        /// (folders are merged): <c>overwrite</c> (default), <c>skip</c>,
        /// <c>skip-same-size</c> (replace only the ones with another size) or
        /// <c>rename</c> (keep both, the new one as <c>name (2).ext</c>). A file
        /// that is replaced stays as it was until the new one is complete.
        /// </summary>
        public string? ExistingFiles { get; set; }

        /// <summary>
        /// Extract the archives (zip, rar, 7z, tar...) when their download
        /// finishes, into a folder named after each one, next to it. The
        /// volumes of a multi-volume archive are extracted together once all
        /// of them are downloaded. Needs the <c>transfers.autoExtract</c> capability.
        /// </summary>
        public bool ExtractArchives { get; set; }

        /// <summary>With <see cref="ExtractArchives"/>: delete each archive (every volume) after a complete extraction.</summary>
        public bool DeleteArchivesAfterExtract { get; set; }

        /// <summary>With <see cref="ExtractArchives"/>: password of protected archives. Kept in memory only.</summary>
        public string? ArchivePassword { get; set; }
    }

    /// <summary>Body of <c>POST /api/v1/transfers/uploads</c>.</summary>
    public class StartUploadRequest
    {
        /// <summary>Destination channel.</summary>
        public string ChannelId { get; set; } = string.Empty;

        /// <summary>Paths relative to the server local root. Folders are pushed recursively.</summary>
        public List<string> LocalPaths { get; set; } = new();

        /// <summary>Destination folder inside the channel, e.g. <c>/backup/</c>. Defaults to the root.</summary>
        public string? TargetPath { get; set; }

        /// <summary>
        /// What to do with the files already in the channel folder: <c>auto</c>
        /// (default: replace them when the local file is newer, else skip),
        /// <c>overwrite</c>, <c>skip</c>, <c>skip-same-size</c> or <c>rename</c>
        /// (keep both, the new one as <c>name (2).ext</c>).
        /// </summary>
        public string? ExistingFiles { get; set; }
    }

    /// <summary>
    /// Body of <c>POST /api/v1/transfers/uploads/preview</c>: the upload body
    /// plus the preview options.
    /// </summary>
    public class UploadPreviewRequest : StartUploadRequest
    {
        /// <summary>
        /// Also look for files whose content is already in the channel at another
        /// path. Reads (hashes) every local file to upload whose size matches a
        /// channel file with a stored hash, so it can take a while on large trees.
        /// Only files uploaded with <c>CheckHash</c> enabled have a stored hash.
        /// </summary>
        public bool FindDuplicates { get; set; }

        /// <summary>Maximum number of per item decisions returned in <c>items</c> (default 500, max 5000).</summary>
        public int? MaxItems { get; set; }
    }

    /// <summary>Body of <c>POST /api/v1/transfers/messages</c>.</summary>
    public class DownloadMessagesRequest
    {
        /// <summary>Chat the messages belong to.</summary>
        public long ChatId { get; set; }

        /// <summary>Telegram message ids carrying the media to download.</summary>
        public List<int> MessageIds { get; set; } = new();

        /// <summary>Destination folder relative to the server local root.</summary>
        public string? TargetPath { get; set; }

        /// <summary>
        /// Extract the archives (zip, rar, 7z, tar...) when their download
        /// finishes, into a folder named after each one, next to it. The
        /// volumes of a multi-volume archive are extracted together once all
        /// of them are downloaded. Needs the <c>transfers.autoExtract</c> capability.
        /// </summary>
        public bool ExtractArchives { get; set; }

        /// <summary>With <see cref="ExtractArchives"/>: delete each archive (every volume) after a complete extraction.</summary>
        public bool DeleteArchivesAfterExtract { get; set; }

        /// <summary>With <see cref="ExtractArchives"/>: password of protected archives. Kept in memory only.</summary>
        public string? ArchivePassword { get; set; }
    }

    /// <summary>Result returned when a transfer batch has been queued.</summary>
    public class TransferAcceptedDto
    {
        /// <summary>Number of items accepted for transfer.</summary>
        public int Accepted { get; set; }

        /// <summary>Ids that could not be resolved and were skipped.</summary>
        public List<string> Skipped { get; set; } = new();

        /// <summary>Id of the batch task, when the operation created one.</summary>
        public string? TaskId { get; set; }
    }

    /// <summary>A transfer restored from MongoDB after an application restart.</summary>
    public class PersistedTaskDto
    {
        public string Id { get; set; } = string.Empty;
        public string InternalId { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string? Name { get; set; }
        public string? ChannelId { get; set; }
        public string? ChannelName { get; set; }
        public long TotalSize { get; set; }
        public long TransmittedBytes { get; set; }
        public int Progress { get; set; }
        public string? SourcePath { get; set; }
        public string? DestinationPath { get; set; }
        public DateTime CreationDate { get; set; }
        public DateTime LastUpdated { get; set; }
        public int RetryCount { get; set; }
        public string? LastError { get; set; }

        public static PersistedTaskDto From(PersistedTaskModel m) => new()
        {
            Id = m.Id,
            InternalId = m.InternalId,
            Type = m.Type.ToString(),
            State = m.State.ToString(),
            Name = m.Name,
            ChannelId = m.ChannelId,
            ChannelName = m.ChannelName,
            TotalSize = m.TotalSize,
            TransmittedBytes = m.TransmittedBytes,
            Progress = m.Progress,
            SourcePath = m.SourcePath,
            DestinationPath = m.DestinationPath,
            CreationDate = m.CreationDate,
            LastUpdated = m.LastUpdated,
            RetryCount = m.RetryCount,
            LastError = m.LastError
        };
    }
}

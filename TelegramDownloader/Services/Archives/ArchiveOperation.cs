namespace TelegramDownloader.Services.Archives
{
    /// <summary>Values of <see cref="ArchiveOperation.Kind"/>.</summary>
    public static class ArchiveKinds
    {
        public const string Extract = "extract";
        public const string Compress = "compress";
    }

    /// <summary>Values of <see cref="ArchiveOperation.Phase"/>.</summary>
    public static class ArchivePhases
    {
        /// <summary>Waiting for the operation in front of it (one runs at a time).</summary>
        public const string Queued = "queued";

        /// <summary>Opening the archive / walking the selection; totals not known yet.</summary>
        public const string Preparing = "preparing";

        /// <summary>Extracting or compressing; the totals are known.</summary>
        public const string Working = "working";

        public const string Done = "done";
        public const string Failed = "failed";
        public const string Cancelled = "cancelled";

        public static bool IsFinal(string phase) => phase == Done || phase == Failed || phase == Cancelled;
    }

    /// <summary>Values of <see cref="ArchiveOperation.ErrorCode"/>: why a failed operation stopped.</summary>
    public static class ArchiveErrorCodes
    {
        public const string PasswordRequired = "password_required";
        public const string WrongPassword = "wrong_password";
        public const string NotEnoughSpace = "not_enough_space";
        public const string MissingVolume = "missing_volume";
        public const string Unsupported = "unsupported";
        public const string Corrupt = "corrupt";
        public const string NotFound = "not_found";
        public const string ToolMissing = "tool_missing";
    }

    /// <summary>An entry that could not be extracted or added.</summary>
    public sealed record ArchiveFailure(string Path, string Reason);

    /// <summary>Immutable copy of an <see cref="ArchiveOperation"/>.</summary>
    public sealed record ArchiveOperationSnapshot(
        string Id,
        string Kind,
        string Source,
        string? Destination,
        bool Automatic,
        string Phase,
        int TotalFiles,
        long TotalBytes,
        int ProcessedFiles,
        long ProcessedBytes,
        string? CurrentItem,
        int FailedCount,
        IReadOnlyList<ArchiveFailure> Failed,
        bool ArchivesDeleted,
        bool CancelRequested,
        string? Error,
        string? ErrorCode,
        DateTime StartedAt,
        DateTime? FinishedAt,
        long Version);

    /// <summary>
    /// Live state of one extraction or compression. Every mutation bumps
    /// <see cref="Version"/> and raises <see cref="Changed"/> (the events hub
    /// throttles it). Thread-safe.
    /// </summary>
    public sealed class ArchiveOperation
    {
        public const int MaxFailuresKept = 100;

        private readonly object _lock = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly List<ArchiveFailure> _failed = new();
        private readonly Func<DateTime> _clock;

        private string _phase = ArchivePhases.Queued;
        private int _totalFiles, _processedFiles, _failedCount;
        private long _totalBytes, _processedBytes, _version;
        private string? _current, _error, _errorCode, _destination;
        private bool _archivesDeleted;
        private DateTime? _finishedAt;

        public ArchiveOperation(string kind, string source, string? destination, bool automatic, Func<DateTime>? clock = null)
        {
            _clock = clock ?? (() => DateTime.UtcNow);
            Id = Guid.NewGuid().ToString("N");
            Kind = kind;
            Source = source;
            _destination = destination;
            Automatic = automatic;
            StartedAt = _clock();
        }

        public string Id { get; }
        public string Kind { get; }

        /// <summary>Archive path (extract) or a description of the selection (compress), relative to the local root.</summary>
        public string Source { get; }

        /// <summary>Started by "extract when the download finishes".</summary>
        public bool Automatic { get; }
        public DateTime StartedAt { get; }

        public event Action<ArchiveOperation>? Changed;

        public CancellationToken Token => _cts.Token;
        public bool CancelRequested => _cts.IsCancellationRequested;
        public string Phase { get { lock (_lock) return _phase; } }
        public bool IsFinished { get { lock (_lock) return ArchivePhases.IsFinal(_phase); } }
        public DateTime? FinishedAt { get { lock (_lock) return _finishedAt; } }
        public int FailedCount { get { lock (_lock) return _failedCount; } }
        public string? Destination { get { lock (_lock) return _destination; } }

        public Task Completion { get; internal set; } = Task.CompletedTask;

        public void Cancel()
        {
            if (IsFinished || _cts.IsCancellationRequested) return;
            try { _cts.Cancel(); } catch (ObjectDisposedException) { }
            Mutate(() => { });
        }

        public void SetPreparing() => Mutate(() => { if (_phase == ArchivePhases.Queued) _phase = ArchivePhases.Preparing; });

        public void SetTotals(int files, long bytes) => Mutate(() =>
        {
            _totalFiles = files;
            _totalBytes = bytes;
            if (!ArchivePhases.IsFinal(_phase)) _phase = ArchivePhases.Working;
        });

        public void SetDestination(string destination) => Mutate(() => _destination = destination);
        public void SetCurrent(string? item) => Mutate(() => _current = item);
        public void AddProcessedFile() => Mutate(() => _processedFiles++);
        public void AddProcessedBytes(long bytes) => Mutate(() => _processedBytes += bytes);
        public void SetArchivesDeleted() => Mutate(() => _archivesDeleted = true);

        public void AddFailure(string path, string reason) => Mutate(() =>
        {
            _failedCount++;
            if (_failed.Count < MaxFailuresKept) _failed.Add(new ArchiveFailure(path, reason));
        });

        internal void Finish(string phase, string? error = null, string? errorCode = null) => Mutate(() =>
        {
            if (ArchivePhases.IsFinal(_phase)) return;
            _phase = phase;
            _error = error;
            _errorCode = errorCode;
            _current = null;
            _finishedAt = _clock();
        });

        public ArchiveOperationSnapshot Snapshot()
        {
            lock (_lock)
            {
                return new ArchiveOperationSnapshot(Id, Kind, Source, _destination, Automatic, _phase,
                    _totalFiles, _totalBytes, _processedFiles, _processedBytes, _current,
                    _failedCount, _failed.ToList(), _archivesDeleted, _cts.IsCancellationRequested,
                    _error, _errorCode, StartedAt, _finishedAt, _version);
            }
        }

        private void Mutate(Action change)
        {
            lock (_lock)
            {
                change();
                _version++;
            }
            try { Changed?.Invoke(this); }
            catch { /* a listener must never break the operation */ }
        }
    }

    /// <summary>
    /// An error that stops an archive operation with a code the clients can
    /// translate (<see cref="ArchiveErrorCodes"/>).
    /// </summary>
    public sealed class ArchiveOperationException : Exception
    {
        public ArchiveOperationException(string code, string message, Exception? inner = null) : base(message, inner)
        {
            Code = code;
        }

        public string Code { get; }
    }
}

using System.Collections.Concurrent;

namespace TelegramDownloader.Services.Archives
{
    /// <summary>Outcome of <see cref="ArchiveOperationRegistry.TryCancel"/>.</summary>
    public enum ArchiveCancelResult
    {
        NotFound,
        AlreadyFinished,
        Cancelling
    }

    /// <summary>
    /// The extractions and compressions of the server. They run one at a time
    /// (they are CPU and disk bound; on a NAS two at once only slow both down):
    /// the rest wait as <c>queued</c>. Finished operations stay readable for
    /// <see cref="Retention"/>.
    /// </summary>
    public sealed class ArchiveOperationRegistry
    {
        public static readonly TimeSpan Retention = TimeSpan.FromMinutes(30);

        private readonly ConcurrentDictionary<string, ArchiveOperation> _operations = new(StringComparer.Ordinal);
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly Func<DateTime> _clock;
        private readonly ILogger<ArchiveOperationRegistry>? _logger;

        public ArchiveOperationRegistry(ILogger<ArchiveOperationRegistry>? logger = null) : this(null, logger) { }

        public ArchiveOperationRegistry(Func<DateTime>? clock, ILogger<ArchiveOperationRegistry>? logger = null)
        {
            _clock = clock ?? (() => DateTime.UtcNow);
            _logger = logger;
        }

        /// <summary>Raised on every change of any operation.</summary>
        public event Action<ArchiveOperation>? Changed;

        /// <summary>Raised once when an operation ends (done, failed or cancelled).</summary>
        public event Action<ArchiveOperation>? Finished;

        /// <summary>
        /// Registers an operation and runs <paramref name="work"/> when its turn
        /// comes. It ends as <c>done</c>, <c>cancelled</c> or <c>failed</c>
        /// (with the code of an <see cref="ArchiveOperationException"/>).
        /// </summary>
        public ArchiveOperation Start(string kind, string source, string? destination, bool automatic,
            Func<ArchiveOperation, CancellationToken, Task> work)
        {
            Prune();
            var operation = new ArchiveOperation(kind, source, destination, automatic, _clock);
            operation.Changed += OnChanged;
            _operations[operation.Id] = operation;
            operation.Completion = Task.Run(() => RunAsync(operation, work));
            return operation;
        }

        private async Task RunAsync(ArchiveOperation operation, Func<ArchiveOperation, CancellationToken, Task> work)
        {
            var entered = false;
            try
            {
                await _gate.WaitAsync(operation.Token);
                entered = true;
                operation.SetPreparing();
                await work(operation, operation.Token);
                operation.Finish(ArchivePhases.Done);
            }
            catch (OperationCanceledException) when (operation.CancelRequested)
            {
                operation.Finish(ArchivePhases.Cancelled);
            }
            catch (ArchiveOperationException ex)
            {
                _logger?.LogWarning("Archive operation {Id} ({Kind}) failed: {Code} {Message}", operation.Id, operation.Kind, ex.Code, ex.Message);
                operation.Finish(ArchivePhases.Failed, ex.Message, ex.Code);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Archive operation {Id} ({Kind}) failed", operation.Id, operation.Kind);
                operation.Finish(ArchivePhases.Failed, ex.Message);
            }
            finally
            {
                if (entered) _gate.Release();
                try { Finished?.Invoke(operation); }
                catch (Exception ex) { _logger?.LogDebug(ex, "Archive operation finish listener failed"); }
            }
        }

        private void OnChanged(ArchiveOperation operation)
        {
            try { Changed?.Invoke(operation); }
            catch (Exception ex) { _logger?.LogDebug(ex, "Archive operation listener failed"); }
        }

        public ArchiveOperation? Get(string id)
        {
            Prune();
            return _operations.TryGetValue(id, out var operation) ? operation : null;
        }

        /// <summary>Running and queued operations first, then the recent ones, newest first.</summary>
        public IReadOnlyList<ArchiveOperationSnapshot> Snapshots()
        {
            Prune();
            return _operations.Values
                .Select(o => o.Snapshot())
                .OrderBy(s => ArchivePhases.IsFinal(s.Phase))
                .ThenByDescending(s => s.StartedAt)
                .ToList();
        }

        public IReadOnlyList<ArchiveOperation> Running() => _operations.Values.Where(o => !o.IsFinished).ToList();

        public ArchiveCancelResult TryCancel(string id)
        {
            var operation = Get(id);
            if (operation == null) return ArchiveCancelResult.NotFound;
            if (operation.IsFinished) return ArchiveCancelResult.AlreadyFinished;
            operation.Cancel();
            return ArchiveCancelResult.Cancelling;
        }

        public void Prune()
        {
            var limit = _clock() - Retention;
            foreach (var (id, operation) in _operations)
            {
                var finished = operation.FinishedAt;
                if (finished.HasValue && finished.Value < limit && _operations.TryRemove(id, out var removed))
                    removed.Changed -= OnChanged;
            }
        }
    }
}

namespace TelegramDownloader.Services.Playback
{
    /// <summary>The bytes of a file as one or several consecutive parts (split files).</summary>
    public interface IPlaybackSource
    {
        /// <summary>Bytes of the whole file.</summary>
        long Length { get; }

        /// <summary>Number of parts (Telegram messages).</summary>
        int PartCount { get; }

        /// <summary>Bytes of part <paramref name="part"/>.</summary>
        long PartSize(int part);

        /// <summary>
        /// The bytes of <paramref name="part"/> from <paramref name="offset"/>
        /// (aligned to <see cref="PlaybackBuffer.Alignment"/>) to its end, in order.
        /// </summary>
        IAsyncEnumerable<byte[]> ReadPart(int part, long offset, CancellationToken ct);
    }

    /// <summary>
    /// Memory shared by every playback buffer: a total cap, split between the
    /// buffers that are open, so several viewers never go over it together.
    /// </summary>
    public sealed class PlaybackMemoryBudget
    {
        private readonly Func<long> _cap;
        private long _held;
        private int _buffers;

        /// <summary>Data kept ahead of the reader whatever the cap (a buffer that cannot keep anything stalls).</summary>
        public const long MinAhead = 4L * 1024 * 1024;

        public PlaybackMemoryBudget(Func<long> cap) => _cap = cap;

        /// <summary>Total bytes allowed for all the buffers.</summary>
        public long Cap => Math.Max(MinAhead, _cap());

        /// <summary>Bytes held right now by all the buffers.</summary>
        public long Held => Interlocked.Read(ref _held);

        /// <summary>Buffers open.</summary>
        public int Buffers => Volatile.Read(ref _buffers);

        internal void Add(long bytes) => Interlocked.Add(ref _held, bytes);
        internal void Release(long bytes) => Interlocked.Add(ref _held, -bytes);
        internal void Register() => Interlocked.Increment(ref _buffers);
        internal void Unregister() => Interlocked.Decrement(ref _buffers);

        /// <summary>How far ahead one buffer may read: what it wants, within its share of the cap.</summary>
        public long TargetFor(long wanted) => Math.Max(MinAhead, Math.Min(wanted, Cap / Math.Max(1, Buffers)));
    }

    /// <summary>
    /// The memory buffer of one playback: it downloads ahead of the reader up
    /// to a target (some seconds of the media), waits until the reader has used
    /// part of it (the refill fraction) and then downloads the next block in one
    /// go, and frees what the reader already took. A read outside of what it holds
    /// (a seek) starts it again from there. Readers of an older start (the
    /// request a seek replaced) get nothing more, so two requests of the same
    /// player never fight over the buffer.
    /// </summary>
    public sealed class PlaybackBuffer : IDisposable
    {
        /// <summary>Telegram serves the parts from offsets aligned to this.</summary>
        public const int Alignment = 512 * 1024;

        /// <summary>A read this far past the end of the buffer waits for the download instead of starting again.</summary>
        public const long JumpTolerance = 8L * 1024 * 1024;

        /// <summary>Kept behind the reader, for the small steps back players do.</summary>
        public const long KeepBehind = 2L * 1024 * 1024;

        /// <summary>Longest wait for data before a read fails.</summary>
        public static TimeSpan ReadTimeout { get; set; } = TimeSpan.FromSeconds(60);

        private readonly IPlaybackSource _source;
        private readonly PlaybackMemoryBudget _budget;
        private readonly Func<long> _wantedAhead;
        private readonly Func<double> _refillFraction;
        private readonly object _sync = new();
        private readonly List<(long Start, byte[] Data)> _chunks = new();
        private long _start, _end, _reader;
        private long _held;
        private int _generation;
        private bool _ended, _disposed, _full;
        private Exception? _error;
        private CancellationTokenSource? _producerCts;
        private TaskCompletionSource _dataChanged = NewSignal();
        private TaskCompletionSource _readerMoved = NewSignal();

        /// <param name="wantedAhead">Bytes it wants ahead of the reader (seconds of media × its bytes per second).</param>
        /// <param name="refillFraction">
        /// Once full, it downloads again when less than this fraction of what it
        /// wants is left ahead (0.5: at half). 1, the default, tops it up all the time.
        /// </param>
        public PlaybackBuffer(IPlaybackSource source, PlaybackMemoryBudget budget, Func<long> wantedAhead, Func<double>? refillFraction = null)
        {
            _source = source;
            _budget = budget;
            _wantedAhead = wantedAhead;
            _refillFraction = refillFraction ?? (() => 1.0);
            _budget.Register();
            LastAccessUtc = DateTime.UtcNow;
        }

        /// <summary>Raised with the bytes of each chunk downloaded.</summary>
        public event Action<int>? Downloaded;

        /// <summary>Last time a reader used it.</summary>
        public DateTime LastAccessUtc { get; private set; }

        public long Length => _source.Length;

        /// <summary>Position of the reader in the file.</summary>
        public long Position { get { lock (_sync) return _reader; } }

        /// <summary>End of what is downloaded.</summary>
        public long BufferedEnd { get { lock (_sync) return _end; } }

        /// <summary>Bytes downloaded ahead of the reader.</summary>
        public long Ahead { get { lock (_sync) return Math.Max(0, _end - Math.Max(_reader, _start)); } }

        /// <summary>Bytes held in memory.</summary>
        public long Held { get { lock (_sync) return _held; } }

        /// <summary>
        /// A reader starts at <paramref name="offset"/>: the buffer starts again
        /// there unless it already holds it (or is about to). Returns the
        /// generation the reader must pass to <see cref="ReadAsync"/>.
        /// </summary>
        public int BeginRead(long offset)
        {
            lock (_sync)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                LastAccessUtc = DateTime.UtcNow;
                bool covered = _producerCts != null && _error == null
                    && offset >= _start
                    && (offset < _end || (!_ended && offset <= _end + JumpTolerance));
                if (!covered)
                    Restart(offset);
                else
                    MoveReader(offset);
                return _generation;
            }
        }

        /// <summary>
        /// Copies the bytes at <paramref name="offset"/> into <paramref name="destination"/>,
        /// waiting for the download when needed. 0 at the end of the file, or
        /// when a newer reader took the buffer over.
        /// </summary>
        public async ValueTask<int> ReadAsync(long offset, Memory<byte> destination, int generation, CancellationToken ct)
        {
            while (true)
            {
                Task changed;
                lock (_sync)
                {
                    if (_disposed || generation != _generation || offset >= _source.Length || destination.Length == 0)
                        return 0;
                    if (_error != null)
                        throw new IOException("The playback buffer could not download the file", _error);
                    LastAccessUtc = DateTime.UtcNow;
                    if (offset < _start)
                    {
                        // Behind what it still holds: start again from there.
                        Restart(offset);
                        generation = _generation;
                    }
                    else if (offset < _end)
                    {
                        int n = CopyAt(offset, destination.Span);
                        MoveReader(offset + n);
                        return n;
                    }
                    else if (_ended)
                    {
                        return 0;
                    }
                    changed = _dataChanged.Task;
                }
                try
                {
                    await changed.WaitAsync(ReadTimeout, ct);
                }
                catch (TimeoutException)
                {
                    throw new IOException($"No data from Telegram for {ReadTimeout.TotalSeconds:F0} s");
                }
            }
        }

        private int CopyAt(long offset, Span<byte> destination)
        {
            // Last chunk starting at or before offset (they are contiguous and sorted)
            int lo = 0, hi = _chunks.Count - 1, index = 0;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (_chunks[mid].Start <= offset) { index = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            int copied = 0;
            for (int i = index; i < _chunks.Count && copied < destination.Length; i++)
            {
                var (start, data) = _chunks[i];
                long from = offset + copied - start;
                if (from < 0 || from >= data.Length)
                    break;
                int n = (int)Math.Min(data.Length - from, destination.Length - copied);
                data.AsSpan((int)from, n).CopyTo(destination[copied..]);
                copied += n;
            }
            return copied;
        }

        private void MoveReader(long position)
        {
            _reader = Math.Max(position, _start);
            // Free what the reader left behind, keeping a little for small steps back.
            int drop = 0;
            long freed = 0;
            while (drop < _chunks.Count && _chunks[drop].Start + _chunks[drop].Data.Length <= _reader - KeepBehind)
            {
                freed += _chunks[drop].Data.Length;
                drop++;
            }
            if (drop > 0)
            {
                _chunks.RemoveRange(0, drop);
                _start = _chunks.Count > 0 ? _chunks[0].Start : _end;
                _held -= freed;
                _budget.Release(freed);
            }
            Pulse(ref _readerMoved);
        }

        private void Restart(long offset)
        {
            // Cancelled, not disposed: the old download may still be checking its token.
            _producerCts?.Cancel();
            ClearChunks();
            (int part, long local) = Locate(offset);
            long aligned = local / Alignment * Alignment;
            long partStart = PartStart(part);
            _start = _end = partStart + aligned;
            _reader = offset;
            _ended = false;
            _full = false;
            _error = null;
            _generation++;
            var cts = new CancellationTokenSource();
            _producerCts = cts;
            int generation = _generation;
            _ = Task.Run(() => ProduceAsync(part, aligned, generation, cts.Token));
            Pulse(ref _dataChanged);
            Pulse(ref _readerMoved);
        }

        private void ClearChunks()
        {
            _budget.Release(_held);
            _held = 0;
            _chunks.Clear();
        }

        private long PartStart(int part)
        {
            long start = 0;
            for (int i = 0; i < part; i++)
                start += _source.PartSize(i);
            return start;
        }

        private (int Part, long Local) Locate(long offset)
        {
            long start = 0;
            for (int i = 0; i < _source.PartCount; i++)
            {
                long size = _source.PartSize(i);
                if (offset < start + size || i == _source.PartCount - 1)
                    return (i, Math.Clamp(offset - start, 0, Math.Max(0, size - 1)));
                start += size;
            }
            return (0, 0);
        }

        private async Task ProduceAsync(int firstPart, long firstOffset, int generation, CancellationToken ct)
        {
            try
            {
                long position;
                lock (_sync) position = _end;
                for (int part = firstPart; part < _source.PartCount; part++)
                {
                    long offset = part == firstPart ? firstOffset : 0;
                    await foreach (byte[] chunk in _source.ReadPart(part, offset, ct).WithCancellation(ct))
                    {
                        if (chunk.Length == 0)
                            continue;
                        await WaitForRoomAsync(ct);
                        lock (_sync)
                        {
                            if (ct.IsCancellationRequested || generation != _generation)
                                return;
                            _chunks.Add((position, chunk));
                            position += chunk.Length;
                            _end = position;
                            // Full from here: the next download waits for the refill level,
                            // even if the reader moves before the producer asks again.
                            if (_end - Math.Max(_reader, _start) >= _budget.TargetFor(_wantedAhead()))
                                _full = true;
                            _held += chunk.Length;
                            _budget.Add(chunk.Length);
                            Pulse(ref _dataChanged);
                        }
                        Downloaded?.Invoke(chunk.Length);
                    }
                }
                lock (_sync)
                {
                    if (generation == _generation)
                    {
                        _ended = true;
                        Pulse(ref _dataChanged);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                lock (_sync)
                {
                    if (generation == _generation)
                    {
                        _error = ex;
                        Pulse(ref _dataChanged);
                    }
                }
            }
        }

        /// <summary>
        /// Waits while it holds what it wants ahead (or the shared cap is used up).
        /// Once it got there, it waits until less than the refill level is left.
        /// </summary>
        private async Task WaitForRoomAsync(CancellationToken ct)
        {
            while (true)
            {
                Task moved;
                lock (_sync)
                {
                    long ahead = _end - Math.Max(_reader, _start);
                    long target = _budget.TargetFor(_wantedAhead());
                    bool overCap = _budget.Held >= _budget.Cap && ahead >= PlaybackMemoryBudget.MinAhead;
                    long resumeBelow = _full ? RefillLevel(target) : target;
                    if (ahead < resumeBelow && !overCap)
                    {
                        _full = false;
                        return;
                    }
                    _full = true;
                    moved = _readerMoved.Task;
                }
                try
                {
                    // Also wakes up now and then: other buffers may free their share.
                    await moved.WaitAsync(TimeSpan.FromSeconds(1), ct);
                }
                catch (TimeoutException)
                {
                }
            }
        }

        /// <summary>Bytes left ahead under which a full buffer downloads again (never less than the minimum kept).</summary>
        private long RefillLevel(long target)
        {
            double fraction = Math.Clamp(_refillFraction(), 0.0, 1.0);
            return Math.Max(Math.Min(PlaybackMemoryBudget.MinAhead, target), (long)(target * fraction));
        }

        private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

        private static void Pulse(ref TaskCompletionSource signal)
        {
            var old = signal;
            signal = NewSignal();
            old.TrySetResult();
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                    return;
                _disposed = true;
                _producerCts?.Cancel();
                _producerCts = null;
                ClearChunks();
                _generation++;
                Pulse(ref _dataChanged);
                Pulse(ref _readerMoved);
            }
            _budget.Unregister();
        }
    }
}

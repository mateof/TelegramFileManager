namespace TelegramDownloader.Services.Transfers
{
    /// <summary>
    /// Current speed of one transfer: the bytes received or sent during the
    /// last few seconds, not the average since it started. Thread-safe: the
    /// parts of a multi-connection transfer report from several threads.
    /// </summary>
    public sealed class TransferRateMeter
    {
        /// <summary>Length of the window the speed is measured over.</summary>
        public static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
        private const int Buckets = 20; // 250 ms each

        private readonly object _sync = new();
        private readonly long[] _bytes = new long[Buckets];
        private readonly long[] _slot = new long[Buckets];
        private readonly Func<long> _now;
        private long _firstTick = -1;

        /// <param name="now">Clock in milliseconds, for tests; defaults to <see cref="Environment.TickCount64"/>.</param>
        public TransferRateMeter(Func<long>? now = null)
        {
            _now = now ?? (() => Environment.TickCount64);
        }

        private static long BucketMs => (long)Window.TotalMilliseconds / Buckets;

        /// <summary>Counts <paramref name="bytes"/> transferred now.</summary>
        public void Add(long bytes)
        {
            if (bytes <= 0)
                return;
            long now = _now();
            long slot = now / BucketMs;
            int i = (int)(slot % Buckets);
            lock (_sync)
            {
                if (_firstTick < 0)
                    _firstTick = now;
                if (_slot[i] != slot)
                {
                    _slot[i] = slot;
                    _bytes[i] = 0;
                }
                _bytes[i] += bytes;
            }
        }

        /// <summary>Forgets everything (a new run of the transfer starts).</summary>
        public void Reset()
        {
            lock (_sync)
            {
                Array.Clear(_bytes);
                Array.Clear(_slot);
                _firstTick = -1;
            }
        }

        /// <summary>
        /// Bytes per second over the last <see cref="Window"/>, or over the time
        /// since the first byte when the transfer is younger than that. 0 when
        /// nothing moved during the window.
        /// </summary>
        public long BytesPerSecond
        {
            get
            {
                long now = _now();
                long current = now / BucketMs;
                long oldest = current - Buckets + 1;
                long total = 0;
                long first;
                lock (_sync)
                {
                    first = _firstTick;
                    for (int i = 0; i < Buckets; i++)
                        if (_slot[i] >= oldest && _slot[i] <= current)
                            total += _bytes[i];
                }
                if (first < 0 || total == 0)
                    return 0;
                // Young transfer: divide by its real age, not the full window, so
                // the first seconds do not read too low.
                double seconds = Math.Min(Window.TotalSeconds, Math.Max(0.5, (now - first) / 1000.0));
                return (long)(total / seconds);
            }
        }
    }
}

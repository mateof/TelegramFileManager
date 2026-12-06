using System.Text.RegularExpressions;

namespace TelegramDownloader.Services.Transfers
{
    /// <summary>
    /// Watches the log of WTelegramClient for the waits Telegram imposes.
    /// WTelegram retries a request after any <c>*_WAIT_X</c> error of up to
    /// <c>FloodRetryThreshold</c> seconds on its own, silently: a transfer that
    /// suddenly drops to almost nothing is often one of those sleeps. They are
    /// counted here and written to the application log (a few per minute at
    /// most), so a slow transfer can be told apart from a throttled one.
    /// </summary>
    public static partial class TelegramThrottleMonitor
    {
        private static long _waits;
        private static long _waitSeconds;
        private static long _lastLogTicks;
        private static long _unloggedWaits;

        /// <summary>Where the waits are reported; set by the Telegram service.</summary>
        public static ILogger? Logger { get; set; }

        /// <summary>Waits seen since the start.</summary>
        public static long Waits => Interlocked.Read(ref _waits);

        /// <summary>Seconds Telegram asked to wait, added up, since the start.</summary>
        public static long WaitSeconds => Interlocked.Read(ref _waitSeconds);

        [GeneratedRegex(@"RpcError\s+(\d+)\s+([A-Z0-9_]+)")]
        private static partial Regex RpcErrorLine();

        /// <summary>One wait in a WTelegram log line, or null: its error and the seconds asked.</summary>
        public static (string Error, int Seconds)? Parse(string line)
        {
            if (string.IsNullOrEmpty(line))
                return null;
            Match m = RpcErrorLine().Match(line);
            if (!m.Success || m.Groups[1].Value != "420")
                return null;
            string error = m.Groups[2].Value;
            Match digits = Regex.Match(error, @"_(\d+)$");
            int seconds = digits.Success ? int.Parse(digits.Groups[1].Value) : 0;
            return (error, seconds);
        }

        /// <summary>Feeds one line of the WTelegram log.</summary>
        public static void Observe(int level, string line)
        {
            if (Parse(line) is not (string error, int seconds))
                return;
            Interlocked.Increment(ref _waits);
            Interlocked.Add(ref _waitSeconds, Math.Max(1, seconds));
            long now = Environment.TickCount64;
            long last = Interlocked.Read(ref _lastLogTicks);
            if (now - last < 10_000 || Interlocked.CompareExchange(ref _lastLogTicks, now, last) != last)
            {
                Interlocked.Increment(ref _unloggedWaits);
                return;
            }
            long more = Interlocked.Exchange(ref _unloggedWaits, 0);
            Logger?.LogWarning("Telegram asked to wait: {Error} ({Seconds} s). WTelegram pauses that request and retries it.{More}",
                error, seconds, more > 0 ? $" {more} more wait(s) since the last report." : string.Empty);
        }
    }
}

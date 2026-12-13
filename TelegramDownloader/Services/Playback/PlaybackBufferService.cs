using System.Collections.Concurrent;
using TelegramDownloader.Data;
using TelegramDownloader.Models;
using TL;

namespace TelegramDownloader.Services.Playback
{
    /// <summary>How the web player gets the audio and video it plays.</summary>
    public static class PlaybackModes
    {
        /// <summary>A copy is kept in the disk cache while it plays (the default).</summary>
        public const string Disk = "disk";
        /// <summary>Each range straight from Telegram, nothing kept.</summary>
        public const string Direct = "direct";
        /// <summary>A memory buffer of some seconds ahead per playback, freed as it plays.</summary>
        public const string Buffer = "buffer";

        /// <summary>Audio only: play it the way the video is played.</summary>
        public const string SameAsVideo = "same";

        public static bool IsValid(string? mode) => mode is Disk or Direct or Buffer;

        /// <summary>The mode for audio: <c>AudioPlaybackMode</c>, or the one of the video when it is "same" or unset.</summary>
        public static string ForAudio(GeneralConfig? config) =>
            IsValid(config?.AudioPlaybackMode) ? config!.AudioPlaybackMode! : Effective(config);

        /// <summary>The mode for a file of that kind.</summary>
        public static string For(GeneralConfig? config, bool isAudio) => isAudio ? ForAudio(config) : Effective(config);

        /// <summary>The mode in use: <c>PlaybackMode</c>, or the older <c>PlaybackDiskCache</c> switch.</summary>
        public static string Effective(GeneralConfig? config)
        {
            if (config == null)
                return Disk;
            if (IsValid(config.PlaybackMode))
                return config.PlaybackMode!;
            return config.PlaybackDiskCache ? Disk : Direct;
        }
    }

    /// <summary>The parts of a channel file, read from Telegram.</summary>
    public sealed class TelegramPlaybackSource : IPlaybackSource
    {
        private readonly ITelegramService _telegram;
        private readonly List<Message> _messages;
        private readonly long[] _sizes;

        private TelegramPlaybackSource(ITelegramService telegram, List<Message> messages)
        {
            _telegram = telegram;
            _messages = messages;
            _sizes = messages.Select(ProgressiveDownloadService.GetDocumentSize).ToArray();
            Length = _sizes.Sum();
            DurationSeconds = messages.Count == 1 ? DurationOf(messages[0]) : null;
        }

        /// <summary>Reads the messages of the file; null when one of them is missing.</summary>
        public static async Task<TelegramPlaybackSource?> OpenAsync(ITelegramService telegram, string channelId, IReadOnlyList<int> messageIds)
        {
            var messages = new List<Message>();
            foreach (int id in messageIds)
            {
                var message = await telegram.getMessageFile(channelId, id);
                if (message == null || ProgressiveDownloadService.GetDocumentSize(message) <= 0)
                    return null;
                messages.Add(message);
            }
            return messages.Count == 0 ? null : new TelegramPlaybackSource(telegram, messages);
        }

        public long Length { get; }
        public int PartCount => _messages.Count;
        public long PartSize(int part) => _sizes[part];

        /// <summary>Duration of the media when Telegram knows it (single message files).</summary>
        public double? DurationSeconds { get; }

        public IAsyncEnumerable<byte[]> ReadPart(int part, long offset, CancellationToken ct) =>
            _telegram.DownloadFileStreamChunks(_messages[part], offset, _sizes[part] - offset, ct);

        private static double? DurationOf(Message message)
        {
            if (message.media is not MessageMediaDocument { document: Document doc })
                return null;
            foreach (var attribute in doc.attributes ?? Array.Empty<DocumentAttribute>())
            {
                if (attribute is DocumentAttributeVideo video && video.duration > 0)
                    return video.duration;
                if (attribute is DocumentAttributeAudio audio && audio.duration > 0)
                    return audio.duration;
            }
            return null;
        }
    }

    /// <summary>
    /// The memory buffers of the playbacks in <see cref="PlaybackModes.Buffer"/>
    /// mode: one per file and viewer, kept while the player asks for it and
    /// closed after a minute without reads. Each one is listed in the transfers
    /// (it can be cancelled from there) with how much it holds ahead.
    /// </summary>
    public sealed class PlaybackBufferService : IDisposable
    {
        /// <summary>A buffer nobody read for this long is closed.</summary>
        public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);

        /// <summary>Bytes per second assumed when Telegram does not know the duration (10 Mbit/s).</summary>
        public const long DefaultBytesPerSecond = 1_250_000;

        private readonly ITelegramService _telegram;
        private readonly TransactionInfoService _tis;
        private readonly ILogger<PlaybackBufferService> _logger;
        private readonly ConcurrentDictionary<string, Lazy<Task<Session?>>> _sessions = new();
        private readonly Timer _cleanup;

        public PlaybackBufferService(ITelegramService telegram, TransactionInfoService tis, ILogger<PlaybackBufferService> logger)
        {
            _telegram = telegram;
            _tis = tis;
            _logger = logger;
            Budget = new PlaybackMemoryBudget(() => Math.Clamp(GeneralConfigStatic.config?.PlaybackBufferMaxMB ?? 256, 16, 4096) * 1024L * 1024L);
            _cleanup = new Timer(_ => CloseIdle(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
        }

        /// <summary>Memory shared by all the buffers.</summary>
        public PlaybackMemoryBudget Budget { get; }

        /// <summary>Seconds of media each buffer wants ahead of the player.</summary>
        public static int SecondsAhead => Math.Clamp(GeneralConfigStatic.config?.PlaybackBufferSeconds ?? 120, 10, 900);

        /// <summary>Once full, a buffer downloads again when less than this percentage of it is left (100: all the time).</summary>
        public static int RefillPercent => Math.Clamp(GeneralConfigStatic.config?.PlaybackBufferRefillPercent ?? 50, 10, 100);

        private sealed class Session
        {
            public required string Key { get; init; }
            public required PlaybackBuffer Buffer { get; init; }
            public required DownloadModel Model { get; init; }
            public required long BytesPerSecond { get; init; }
        }

        /// <summary>
        /// The buffer of <paramref name="key"/> (a file and a viewer), created
        /// on the first request. Null when the file cannot be read from Telegram.
        /// </summary>
        public async Task<PlaybackBuffer?> GetOrCreateAsync(string key, string channelId, IReadOnlyList<int> messageIds, string name)
        {
            while (true)
            {
                var lazy = _sessions.GetOrAdd(key, k => new Lazy<Task<Session?>>(() => CreateAsync(k, channelId, messageIds, name)));
                Session? session;
                try
                {
                    session = await lazy.Value;
                }
                catch
                {
                    _sessions.TryRemove(new KeyValuePair<string, Lazy<Task<Session?>>>(key, lazy));
                    throw;
                }
                if (session == null)
                {
                    _sessions.TryRemove(new KeyValuePair<string, Lazy<Task<Session?>>>(key, lazy));
                    return null;
                }
                if (session.Model.state != StateTask.Canceled)
                    return session.Buffer;
                // Cancelled from the transfers: a new playback starts a new buffer.
                Close(key);
            }
        }

        /// <summary>A buffer of its own (not shared with other requests), e.g. to feed FFmpeg. Close it with <see cref="Close"/>.</summary>
        public Task<PlaybackBuffer?> OpenPrivateAsync(string channelId, IReadOnlyList<int> messageIds, string name, out string key)
        {
            key = "private:" + Guid.NewGuid().ToString("N");
            return GetOrCreateAsync(key, channelId, messageIds, name);
        }

        private async Task<Session?> CreateAsync(string key, string channelId, IReadOnlyList<int> messageIds, string name)
        {
            var source = await TelegramPlaybackSource.OpenAsync(_telegram, channelId, messageIds);
            if (source == null)
                return null;
            long bytesPerSecond = source.DurationSeconds is double d && d > 0
                ? Math.Max(64_000, (long)(source.Length / d))
                : DefaultBytesPerSecond;
            var buffer = new PlaybackBuffer(source, Budget, () => SecondsAhead * bytesPerSecond, () => RefillPercent / 100.0);
            var model = new DownloadModel
            {
                tis = _tis,
                action = "Buffer",
                name = name,
                _size = source.Length,
                startDate = DateTime.Now,
                channelName = SafeChatName(channelId)
            };
            model.PlaybackBuffer = () => new PlaybackBufferStatus(buffer.Ahead, buffer.Ahead / (double)bytesPerSecond, buffer.Held);
            buffer.Downloaded += bytes => model.ReportStreamed(buffer.BufferedEnd, bytes, source.Length);
            _tis.addToDownloadList(model);
            _logger.LogInformation("Playback buffer opened for {Name}: {Seconds} s ahead ≈ {AheadMB:F0} MB ({Rate:F1} Mbit/s{Guess}), memory cap {CapMB} MB",
                name, SecondsAhead, SecondsAhead * bytesPerSecond / (1024.0 * 1024.0), bytesPerSecond * 8 / 1_000_000.0,
                source.DurationSeconds == null ? ", duration unknown" : string.Empty, Budget.Cap / (1024 * 1024));
            return new Session { Key = key, Buffer = buffer, Model = model, BytesPerSecond = bytesPerSecond };
        }

        private string? SafeChatName(string channelId)
        {
            try { return _telegram.getChatName(Convert.ToInt64(channelId)); }
            catch { return null; }
        }

        /// <summary>Closes the buffer of <paramref name="key"/> and frees its memory.</summary>
        public void Close(string key)
        {
            if (!_sessions.TryRemove(key, out var lazy) || !lazy.IsValueCreated)
                return;
            _ = lazy.Value.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully && t.Result is Session s)
                    Dispose(s);
            }, TaskScheduler.Default);
        }

        private void Dispose(Session s)
        {
            s.Buffer.Dispose();
            if (s.Model.state == StateTask.Working)
            {
                s.Model.state = StateTask.Completed;
                s.Model.endnDate = DateTime.Now;
            }
            _tis.deleteDownloadInList(s.Model);
        }

        /// <summary>Closes the buffers nobody reads any more, or cancelled from the transfers.</summary>
        public void CloseIdle()
        {
            foreach (var (key, lazy) in _sessions)
            {
                if (!lazy.IsValueCreated || !lazy.Value.IsCompletedSuccessfully || lazy.Value.Result is not Session s)
                    continue;
                if (s.Model.state == StateTask.Canceled || DateTime.UtcNow - s.Buffer.LastAccessUtc > IdleTimeout)
                {
                    _logger.LogInformation("Playback buffer closed for {Name}", s.Model.name);
                    Close(key);
                }
            }
        }

        public void Dispose()
        {
            _cleanup.Dispose();
            foreach (var key in _sessions.Keys.ToList())
                Close(key);
        }
    }
}

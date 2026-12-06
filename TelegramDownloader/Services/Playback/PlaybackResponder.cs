using System.Buffers;
using System.Web;
using Microsoft.AspNetCore.Mvc;
using TelegramDownloader.Data;
using TelegramDownloader.Models;

namespace TelegramDownloader.Services.Playback
{
    /// <summary>
    /// Playback without the disk cache, shared by every endpoint that plays
    /// media (web/v1, the TFM Audio stream, FFmpeg transcoding): answering a
    /// range from the memory buffer of the playback, and feeding a process
    /// (FFmpeg) from Telegram, through a buffer or straight.
    /// </summary>
    public static class PlaybackResponder
    {
        private const int CopySize = 256 * 1024;

        /// <summary>
        /// Key of the buffer of a file for the viewer of <paramref name="http"/>
        /// (address and user agent), so the requests of one player share it.
        /// What made the request (<c>Sec-Fetch-Dest</c>: the media element, or
        /// a script download) is part of it: a page that plays a file while it
        /// also downloads it (the TFM Audio PWA caching the song it plays) reads
        /// it from two places at once, and one buffer for both would take each
        /// read for a seek and cut the other request.
        /// </summary>
        public static string ViewerKey(HttpContext http, string channelId, string fileKey)
        {
            string viewer = $"{http.Connection.RemoteIpAddress}|{http.Request.Headers.UserAgent}|{http.Request.Headers["Sec-Fetch-Dest"]}";
            return $"{channelId}:{fileKey}:{viewer.GetHashCode():x8}";
        }

        /// <summary>
        /// Answers a range from the memory buffer of this playback: it downloads
        /// some seconds ahead of the player and frees what was already sent, so
        /// nothing is written to disk and the memory stays bounded. Open-ended
        /// ranges (and requests without one) are answered to the end of the
        /// file: the player reads as it needs and the buffer follows it.
        /// </summary>
        public static async Task<IActionResult> ServeBufferAsync(
            HttpContext http,
            ILogger logger,
            string channelId,
            string fileKey,
            string name,
            IReadOnlyList<int> messageIds,
            string mimeType,
            long from,
            long? to,
            bool hasRange)
        {
            var playback = http.RequestServices.GetRequiredService<PlaybackBufferService>();
            PlaybackBuffer? buffer;
            try
            {
                buffer = await playback.GetOrCreateAsync(ViewerKey(http, channelId, fileKey), channelId, messageIds, name);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not open the playback buffer of {FileName}", name);
                return new StatusCodeResult(StatusCodes.Status502BadGateway);
            }
            if (buffer == null)
                return new NotFoundResult();

            long totalLength = buffer.Length;
            var response = http.Response;
            if (from >= totalLength)
            {
                response.Headers["Content-Range"] = $"bytes */{totalLength}";
                return new StatusCodeResult(StatusCodes.Status416RangeNotSatisfiable);
            }
            long end = hasRange && to.HasValue && to.Value < totalLength ? to.Value : totalLength - 1;
            long length = end - from + 1;

            int generation = buffer.BeginRead(from);
            response.StatusCode = StatusCodes.Status206PartialContent;
            response.ContentType = mimeType;
            response.ContentLength = length;
            response.Headers["Content-Range"] = $"bytes {from}-{end}/{totalLength}";
            response.Headers["Accept-Ranges"] = "bytes";
            response.Headers["Content-Disposition"] = $"inline; filename=\"{HttpUtility.UrlEncode(name)}\"";

            var ct = http.RequestAborted;
            byte[] chunk = ArrayPool<byte>.Shared.Rent(CopySize);
            try
            {
                long position = from;
                while (position <= end)
                {
                    int want = (int)Math.Min(CopySize, end - position + 1);
                    int n = await buffer.ReadAsync(position, chunk.AsMemory(0, want), generation, ct);
                    if (n == 0)
                        break; // a newer request of the player took the buffer over
                    await response.Body.WriteAsync(chunk.AsMemory(0, n), ct);
                    position += n;
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Playback buffer of {FileName} stopped", name);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }
            return new EmptyResult();
        }

        /// <summary>
        /// Feeds <paramref name="input"/> (FFmpeg's) with the whole file in
        /// order, from a memory buffer of its own (<see cref="PlaybackModes.Buffer"/>)
        /// or straight from Telegram, then closes it. Nothing touches the disk.
        /// </summary>
        public static Func<Stream, CancellationToken, Task> Feed(HttpContext http, string mode, string channelId, IReadOnlyList<int> messageIds, string name) =>
            mode == PlaybackModes.Buffer
                ? (input, ct) => FeedFromBufferAsync(http.RequestServices.GetRequiredService<PlaybackBufferService>(), channelId, messageIds, name, input, ct)
                : (input, ct) => FeedFromTelegramAsync(http.RequestServices.GetRequiredService<ITelegramService>(), channelId, messageIds, input, ct);

        public static async Task FeedFromTelegramAsync(ITelegramService telegram, string channelId, IReadOnlyList<int> messageIds, Stream input, CancellationToken ct)
        {
            try
            {
                foreach (int id in messageIds)
                {
                    var message = await telegram.getMessageFile(channelId, id);
                    long size = ProgressiveDownloadService.GetDocumentSize(message);
                    if (message == null || size <= 0)
                        throw new InvalidOperationException($"Message {id} of the file was not found");
                    await foreach (var chunk in telegram.DownloadFileStreamChunks(message, 0, size, ct))
                        await input.WriteAsync(chunk, ct);
                }
            }
            catch (IOException)
            {
                // The process closed its input (it stopped or the client left).
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                try { input.Close(); } catch { }
            }
        }

        public static async Task FeedFromBufferAsync(PlaybackBufferService playback, string channelId, IReadOnlyList<int> messageIds, string name, Stream input, CancellationToken ct)
        {
            string? key = null;
            byte[] chunk = ArrayPool<byte>.Shared.Rent(CopySize);
            try
            {
                var buffer = await playback.OpenPrivateAsync(channelId, messageIds, name, out key);
                if (buffer == null)
                    return;
                int generation = buffer.BeginRead(0);
                long position = 0;
                while (true)
                {
                    int n = await buffer.ReadAsync(position, chunk.AsMemory(0, CopySize), generation, ct);
                    if (n == 0)
                        break;
                    await input.WriteAsync(chunk.AsMemory(0, n), ct);
                    position += n;
                }
            }
            catch (IOException)
            {
                // The process closed its input (it stopped or the client left).
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
                if (key != null)
                    playback.Close(key);
                try { input.Close(); } catch { }
            }
        }
    }
}

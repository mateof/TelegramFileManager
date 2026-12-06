using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;
using TelegramDownloader.Data;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Services;
using TelegramDownloader.Services.Playback;
using static TelegramDownloader.Models.GeneralConfigStatic;

namespace TelegramDownloader.Controllers
{
    [Route("api/video")]
    [ApiController]
    public class VideoStreamController : ControllerBase
    {
        private readonly ITelegramService _ts;
        private readonly IFileService _fs;
        private readonly ILogger<VideoStreamController> _logger;
        private readonly TransactionInfoService _tis;

        // Formats that need transcoding (not natively supported by browsers)
        private static readonly HashSet<string> TranscodingRequiredFormats = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mkv", ".avi", ".wmv", ".flv", ".mov", ".m4v", ".3gp", ".ts", ".mts", ".m2ts", ".vob", ".divx", ".xvid"
        };

        // Formats natively supported by most browsers
        private static readonly HashSet<string> NativeFormats = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".webm", ".ogg", ".ogv"
        };

        public VideoStreamController(ITelegramService ts, IFileService fs, ILogger<VideoStreamController> logger, TransactionInfoService tis)
        {
            _ts = ts;
            _fs = fs;
            _logger = logger;
            _tis = tis;
        }

        /// <summary>
        /// Check if a video format requires transcoding
        /// </summary>
        [HttpGet("needs-transcode")]
        public IActionResult NeedsTranscode([FromQuery] string fileName)
        {
            var extension = Path.GetExtension(fileName);
            var needsTranscode = TranscodingRequiredFormats.Contains(extension);
            return Ok(new { needsTranscode, extension });
        }

        /// <summary>
        /// Stream video with transcoding support for non-browser formats
        /// </summary>
        [HttpGet("stream/{idChannel}/{idFile}/{name}")]
        public async Task<IActionResult> StreamVideo(string idChannel, string idFile, string name)
        {
            var extension = Path.GetExtension(name).ToLowerInvariant();

            // If format is natively supported, redirect to regular file stream
            if (NativeFormats.Contains(extension))
            {
                return Redirect($"/api/File/GetFileStream/{idChannel}/{idFile}/{name}");
            }

            // Check if transcoding is enabled in config
            if (!GeneralConfigStatic.config.EnableVideoTranscoding)
            {
                _logger.LogInformation("Video transcoding is disabled in configuration");
                return StatusCode(403, new {
                    error = "Video transcoding is disabled",
                    message = "This video format requires transcoding. Enable 'Video Transcoding' in Settings to play this file.",
                    format = extension
                });
            }

            // Check if FFmpeg is available
            if (!IsFFmpegAvailable())
            {
                _logger.LogWarning("FFmpeg not available, falling back to direct stream");
                return Redirect($"/api/File/GetFileStream/{idChannel}/{idFile}/{name}");
            }

            try
            {
                var file = await _fs.getItemById(idChannel, idFile);
                if (file == null)
                {
                    return NotFound("File not found");
                }

                // Without the disk cache (direct or memory buffer mode) FFmpeg
                // reads the file from Telegram through a pipe, unless a complete
                // copy is already in the cache.
                string cachedPath = CachePathOf(idChannel, file, name);
                bool cachedComplete = System.IO.File.Exists(cachedPath) && new FileInfo(cachedPath).Length >= file.Size;
                string playbackMode = PlaybackModes.Effective(GeneralConfigStatic.config);
                if (playbackMode != PlaybackModes.Disk && !cachedComplete)
                {
                    var messageIds = ProgressiveDownloadService.GetMessageIds(file);
                    if (messageIds == null || messageIds.Count == 0)
                        return NotFound("File not found");
                    SetTranscodeHeaders();
                    _logger.LogInformation("Starting FFmpeg transcoding for {FileName} from Telegram ({Mode})", name, playbackMode);
                    Func<Stream, CancellationToken, Task> feed = playbackMode == PlaybackModes.Buffer
                        ? (input, ct) => FeedFromBuffer(idChannel, messageIds, name, input, ct)
                        : (input, ct) => FeedFromTelegram(idChannel, messageIds, input, ct);
                    await TranscodeAndStream("pipe:0", Response.Body, HttpContext.RequestAborted, feed);
                    return new EmptyResult();
                }

                // Get the source file path (download first if needed)
                string sourcePath = await EnsureFileDownloaded(idChannel, file, name);
                if (string.IsNullOrEmpty(sourcePath))
                {
                    return StatusCode(500, "Failed to prepare source file");
                }

                SetTranscodeHeaders();
                _logger.LogInformation("Starting FFmpeg transcoding for {FileName}", name);

                // Start FFmpeg transcoding process
                await TranscodeAndStream($"\"{sourcePath}\"", Response.Body, HttpContext.RequestAborted);

                return new EmptyResult();
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Client closed connection during video transcode - File: {FileName}", name);
                return new EmptyResult();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error transcoding video {FileName}", name);
                return StatusCode(500, "Transcoding failed");
            }
        }

        /// <summary>
        /// Get video info (duration, codec, etc.)
        /// </summary>
        [HttpGet("info/{idChannel}/{idFile}/{name}")]
        public async Task<IActionResult> GetVideoInfo(string idChannel, string idFile, string name)
        {
            try
            {
                var file = await _fs.getItemById(idChannel, idFile);
                if (file == null)
                {
                    return NotFound();
                }

                var extension = Path.GetExtension(name).ToLowerInvariant();
                var needsTranscode = TranscodingRequiredFormats.Contains(extension);
                var ffmpegAvailable = IsFFmpegAvailable();

                return Ok(new
                {
                    fileName = name,
                    extension,
                    needsTranscode,
                    ffmpegAvailable,
                    canPlay = !needsTranscode || ffmpegAvailable,
                    streamUrl = needsTranscode && ffmpegAvailable
                        ? $"/api/video/stream/{idChannel}/{idFile}/{name}"
                        : $"/api/File/GetFileStream/{idChannel}/{idFile}/{name}"
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting video info");
                return StatusCode(500, ex.Message);
            }
        }

        private bool IsFFmpegAvailable()
        {
            try
            {
                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "ffmpeg",
                        Arguments = "-version",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }
                };
                process.Start();
                process.WaitForExit(5000);
                return process.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        private void SetTranscodeHeaders()
        {
            Response.ContentType = "video/mp4";
            Response.Headers["Accept-Ranges"] = "none"; // Transcoded streams don't support range requests well
            Response.Headers["Cache-Control"] = "no-cache";
        }

        private static string CachePathOf(string idChannel, BsonFileManagerModel file, string name)
        {
            string tempFileName = $"{idChannel}-{(file.MessageId != null ? file.MessageId.ToString() : file.Id)}-{name}";
            return Path.Combine(FileService.TEMPDIR, "_temp", tempFileName);
        }

        /// <summary>
        /// Writes the file, message after message (split files), from Telegram
        /// into FFmpeg's input, then closes it. Nothing is written to disk.
        /// </summary>
        private async Task FeedFromTelegram(string idChannel, List<int> messageIds, Stream input, CancellationToken ct)
        {
            try
            {
                foreach (int id in messageIds)
                {
                    var message = await _ts.getMessageFile(idChannel, id);
                    long size = ProgressiveDownloadService.GetDocumentSize(message);
                    if (message == null || size <= 0)
                        throw new InvalidOperationException($"Message {id} of the file was not found");
                    await foreach (var chunk in _ts.DownloadFileStreamChunks(message, 0, size, ct))
                        await input.WriteAsync(chunk, ct);
                }
            }
            catch (IOException)
            {
                // FFmpeg closed its input (it stopped or the client left).
            }
            finally
            {
                try { input.Close(); } catch { }
            }
        }

        /// <summary>
        /// Feeds FFmpeg from a memory buffer of its own: it downloads some
        /// seconds ahead of what FFmpeg has read and frees the rest; FFmpeg
        /// reads only as fast as the player takes the transcoded video.
        /// </summary>
        private async Task FeedFromBuffer(string idChannel, List<int> messageIds, string name, Stream input, CancellationToken ct)
        {
            var playback = HttpContext.RequestServices.GetRequiredService<PlaybackBufferService>();
            string key = null;
            byte[] chunk = System.Buffers.ArrayPool<byte>.Shared.Rent(256 * 1024);
            try
            {
                var buffer = await playback.OpenPrivateAsync(idChannel, messageIds, name, out key);
                if (buffer == null)
                    return;
                int generation = buffer.BeginRead(0);
                long position = 0;
                while (true)
                {
                    int n = await buffer.ReadAsync(position, chunk.AsMemory(0, 256 * 1024), generation, ct);
                    if (n == 0)
                        break;
                    await input.WriteAsync(chunk.AsMemory(0, n), ct);
                    position += n;
                }
            }
            catch (IOException)
            {
                // FFmpeg closed its input (it stopped or the client left).
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(chunk);
                if (key != null)
                    playback.Close(key);
                try { input.Close(); } catch { }
            }
        }

        private async Task<string> EnsureFileDownloaded(string idChannel, BsonFileManagerModel file, string name)
        {
            string tempPath = CachePathOf(idChannel, file, name);

            // Check if file already exists and is complete
            if (System.IO.File.Exists(tempPath))
            {
                var fileInfo = new FileInfo(tempPath);
                if (fileInfo.Length >= file.Size)
                {
                    return tempPath;
                }
            }

            // Download the file first
            try
            {
                var message = await _ts.getMessageFile(idChannel, file.MessageId ?? file.ListMessageId.FirstOrDefault());
                if (message == null)
                {
                    return null;
                }

                ChatMessages cm = new ChatMessages { message = message };

                Directory.CreateDirectory(Path.GetDirectoryName(tempPath));

                using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
                {
                    var dm = new DownloadModel
                    {
                        tis = _tis,
                        startDate = DateTime.Now,
                        path = tempPath,
                        name = name,
                        _size = file.Size,
                        channelName = _ts.getChatName(Convert.ToInt64(idChannel))
                    };
                    _tis.addToDownloadList(dm);
                    await _ts.DownloadFileAndReturn(cm, fs, model: dm);
                }

                return tempPath;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to download file for transcoding");
                return null;
            }
        }

        /// <param name="input">FFmpeg input: a quoted path, or <c>pipe:0</c> with <paramref name="feed"/>.</param>
        /// <param name="feed">Writes the source into FFmpeg's standard input (pipe mode).</param>
        private async Task TranscodeAndStream(string input, Stream outputStream, CancellationToken cancellationToken, Func<Stream, CancellationToken, Task> feed = null)
        {
            // FFmpeg arguments for transcoding to browser-compatible MP4
            // -i: input file
            // -c:v libx264: use H.264 video codec
            // -preset ultrafast: fastest encoding (lower quality but real-time)
            // -crf 23: quality level (18-28 is good, lower = better quality)
            // -c:a aac: use AAC audio codec
            // -b:a 128k: audio bitrate
            // -movflags frag_keyframe+empty_moov+faststart: enable streaming
            // -f mp4: output format
            // pipe:1: output to stdout

            var ffmpegArgs = $"-i {input} " +
                            "-c:v libx264 -preset ultrafast -crf 23 " +
                            "-c:a aac -b:a 128k " +
                            "-movflags frag_keyframe+empty_moov+faststart " +
                            "-f mp4 pipe:1";

            _logger.LogDebug("FFmpeg command: ffmpeg {Args}", ffmpegArgs);

            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = ffmpegArgs,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = feed != null,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            Task feeding = feed == null ? Task.CompletedTask : Task.Run(() => feed(process.StandardInput.BaseStream, cancellationToken), cancellationToken);

            // Log FFmpeg stderr for debugging (async)
            _ = Task.Run(async () =>
            {
                using var reader = process.StandardError;
                while (!reader.EndOfStream && !cancellationToken.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync();
                    if (!string.IsNullOrEmpty(line))
                    {
                        _logger.LogDebug("FFmpeg: {Line}", line);
                    }
                }
            }, cancellationToken);

            try
            {
                // Stream FFmpeg output directly to the response
                await process.StandardOutput.BaseStream.CopyToAsync(outputStream, 64 * 1024, cancellationToken);
                await outputStream.FlushAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Transcoding cancelled by client");
            }
            finally
            {
                if (!process.HasExited)
                {
                    try
                    {
                        process.Kill(true);
                    }
                    catch { }
                }
                // The feeder ends once FFmpeg's input is closed; its errors are not news.
                _ = feeding.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
        }
    }
}

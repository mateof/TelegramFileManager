using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc;
using TelegramDownloader.Data;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services;
using TelegramDownloader.Services.Api;
using TelegramDownloader.Services.Audio;
using TL;

namespace TelegramDownloader.Controllers.Api.V1
{
    /// <summary>
    /// Music details of channel files that do not need the file itself: cue
    /// sheets (an album in one file, split into tracks) and the title,
    /// performer, duration and cover Telegram keeps for every audio document.
    /// </summary>
    [Route("api/v1/channels/{channelId}/files")]
    [Tags("Files")]
    [RequireTelegramSession]
    public class AudioDetailsController : ApiV1ControllerBase
    {
        /// <summary>Most entries one audio-info request may ask for.</summary>
        public const int MaxAudioInfoIds = 500;

        // Telegram audio attributes never change for a message: keep them.
        private static readonly ConcurrentDictionary<string, AudioAttributes> AudioCache = new();
        private const int AudioCacheLimit = 50_000;

        private readonly IDbService _db;
        private readonly ITelegramService _telegram;
        private readonly ILogger<AudioDetailsController> _logger;

        public AudioDetailsController(IDbService db, ITelegramService telegram, ILogger<AudioDetailsController> logger)
        {
            _db = db;
            _telegram = telegram;
            _logger = logger;
        }

        /// <summary>Reads a cue sheet and matches its tracks with the audio files next to it.</summary>
        /// <remarks>
        /// <c>fileId</c> is the <c>.cue</c> entry. Each track carries the
        /// audio entry that holds it (with its <c>contentUrl</c> and
        /// <c>streamUrl</c>) and where it starts and ends in that file, in
        /// seconds; players clip the file to that range. The last track of a
        /// file has no <c>end</c>: it plays to the end of the file.
        /// </remarks>
        /// <param name="channelId">Channel that holds the files.</param>
        /// <param name="fileId">Id of the cue sheet entry.</param>
        /// <param name="collectionId">Read the entries from this shared collection.</param>
        [HttpGet("{fileId}/cue")]
        [ProducesResponseType(typeof(ApiResult<ApiCueSheetDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Cue(string channelId, string fileId, [FromQuery] string? collectionId = null)
        {
            collectionId = FilesController.NormalizeCollection(collectionId);
            var dbName = FilesController.DbFor(channelId, collectionId);
            var collection = FilesController.CollectionFor(collectionId);
            try
            {
                var entry = await _db.getFileById(dbName, fileId, collection);
                if (entry == null || !entry.IsFile)
                    return NotFoundResult("File not found", ApiErrorCodes.FileNotFound);
                if (!IsCue(entry.Name))
                    return BadRequestResult("The file is not a cue sheet");
                if (entry.Size > CueSheet.MaxBytes)
                    return BadRequestResult("The file is too big for a cue sheet");

                var bytes = await ReadSmallFile(channelId, entry);
                if (bytes == null)
                    return NotFoundResult("The Telegram message of this file was not found", ApiErrorCodes.FileNotFound);

                var sheet = CueSheet.Parse(bytes);
                var siblings = await _db.getAllFilesInDirectoryPath(dbName, entry.FilterPath, collection) ?? new List<BsonFileManagerModel>();
                var files = siblings.Where(s => s.IsFile && !string.IsNullOrEmpty(s.Name))
                    .GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                var dto = BuildCueDto(entry.Id, entry.Name, sheet, files.Keys,
                    name => ApiFileDto.FromBson(files[name], channelId, BaseUrl, collectionId));
                return OkResult(dto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading cue sheet {FileId} of channel {ChannelId}", fileId, channelId);
                return ErrorResult("Could not read the cue sheet", ex);
            }
        }

        /// <summary>The audio details Telegram keeps for these files, without downloading them.</summary>
        /// <remarks>
        /// Telegram stores the duration, title and performer of every audio
        /// document, and music usually carries its cover as the document
        /// thumbnail. Players can show them in lists and in the queue before
        /// a byte of the file is read. Entries that are not found, folders,
        /// and files whose message has no audio details come back with null
        /// fields. The details are kept in memory after the first request.
        /// </remarks>
        /// <param name="channelId">Channel that holds the files.</param>
        /// <param name="request">Entry ids (up to 500) and an optional shared collection.</param>
        [HttpPost("audio-info")]
        [ProducesResponseType(typeof(ApiResult<List<ApiAudioInfoDto>>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> AudioInfo(string channelId, [FromBody] AudioInfoRequest request)
        {
            var ids = request?.FileIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList() ?? new List<string>();
            if (ids.Count == 0) return OkResult(new List<ApiAudioInfoDto>());
            if (ids.Count > MaxAudioInfoIds)
                return BadRequestResult($"At most {MaxAudioInfoIds} files per request");
            if (!long.TryParse(channelId, out var chatId))
                return BadRequestResult("Invalid channel id");

            try
            {
                var collectionId = FilesController.NormalizeCollection(request!.CollectionId);
                var dbName = FilesController.DbFor(channelId, collectionId);
                var collection = FilesController.CollectionFor(collectionId);

                var messageOf = new Dictionary<string, int>();
                foreach (var id in ids)
                {
                    var entry = await _db.getFileById(dbName, id, collection);
                    if (entry == null || !entry.IsFile) continue;
                    var messageId = entry.MessageId ?? entry.ListMessageId?.FirstOrDefault();
                    if (messageId is > 0) messageOf[id] = messageId.Value;
                }

                var missing = messageOf.Values.Distinct().Where(m => !AudioCache.ContainsKey(Key(channelId, m))).ToList();
                if (missing.Count > 0)
                {
                    var messages = await _telegram.getMessagesById(chatId, missing);
                    if (AudioCache.Count + missing.Count > AudioCacheLimit) AudioCache.Clear();
                    var byId = messages.ToDictionary(m => m.id);
                    foreach (var m in missing)
                        AudioCache[Key(channelId, m)] = byId.TryGetValue(m, out var message) ? AudioAttributes.From(message) : AudioAttributes.None;
                }

                var result = ids.Select(id =>
                {
                    var dto = new ApiAudioInfoDto { FileId = id };
                    if (!messageOf.TryGetValue(id, out var messageId)) return dto;
                    dto.MessageId = messageId;
                    if (AudioCache.TryGetValue(Key(channelId, messageId), out var a))
                    {
                        dto.Duration = a.Duration;
                        dto.Title = a.Title;
                        dto.Performer = a.Performer;
                        dto.HasCover = a.HasCover;
                        if (a.HasCover) dto.CoverUrl = MediaUrlBuilder.Thumbnail(BaseUrl, channelId, messageId);
                    }
                    return dto;
                }).ToList();
                return OkResult(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading audio details of channel {ChannelId}", channelId);
                return ErrorResult("Could not read the audio details", ex);
            }
        }

        public static bool IsCue(string? name) =>
            string.Equals(Path.GetExtension(name ?? string.Empty), ".cue", StringComparison.OrdinalIgnoreCase);

        public static bool IsAudio(string name) => ApiFileDto.CategoryOf(Path.GetExtension(name)) == "Audio";

        /// <summary>The DTO of a parsed sheet, given how to describe each matched sibling.</summary>
        public static ApiCueSheetDto BuildCueDto(string id, string name, CueSheet sheet, IReadOnlyCollection<string> siblings, Func<string, ApiFileDto> describe)
        {
            var matched = sheet.MatchFiles(name, siblings, IsAudio);
            var described = matched.Values.Distinct(StringComparer.OrdinalIgnoreCase)
                .ToDictionary(n => n, describe, StringComparer.OrdinalIgnoreCase);
            return new ApiCueSheetDto
            {
                Id = id,
                Name = name,
                Title = sheet.Title,
                Performer = sheet.Performer,
                Date = sheet.Date,
                Genre = sheet.Genre,
                MissingFiles = sheet.Files.Where(f => !matched.ContainsKey(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Tracks = sheet.Tracks.Select(t => new ApiCueTrackDto
                {
                    Number = t.Number,
                    Title = t.Title,
                    Performer = t.Performer,
                    Start = t.Start,
                    End = sheet.EndOf(t),
                    FileName = t.File,
                    File = matched.TryGetValue(t.File, out var sibling) ? described[sibling] : null
                }).ToList()
            };
        }

        /// <summary>The bytes of a small file, from the server cache or Telegram (then cached).</summary>
        private async Task<byte[]?> ReadSmallFile(string channelId, BsonFileManagerModel entry)
        {
            var folder = Path.Combine(FileService.TEMPDIR, "_temp");
            Directory.CreateDirectory(folder);
            var key = entry.MessageId != null ? entry.MessageId.ToString() : entry.Id;
            var cachePath = Path.Combine(folder, $"{channelId}-{key}-{entry.Name}");
            if (System.IO.File.Exists(cachePath) && new FileInfo(cachePath).Length >= entry.Size)
                return await System.IO.File.ReadAllBytesAsync(cachePath);

            var messageId = entry.MessageId ?? entry.ListMessageId?.FirstOrDefault();
            if (messageId is not > 0) return null;
            var message = await _telegram.getMessageFile(channelId, messageId.Value);
            if (message == null) return null;

            using var buffer = new MemoryStream();
            await foreach (var chunk in _telegram.DownloadFileStreamChunks(message, 0, Math.Max(entry.Size, 1), HttpContext.RequestAborted))
                buffer.Write(chunk, 0, chunk.Length);
            var bytes = buffer.ToArray();
            if (entry.Size > 0 && bytes.Length > entry.Size) bytes = bytes[..(int)entry.Size];
            try { await System.IO.File.WriteAllBytesAsync(cachePath, bytes); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not cache cue sheet {Name}", entry.Name); }
            return bytes;
        }

        private static string Key(string channelId, int messageId) => $"{channelId}:{messageId}";

        private sealed record AudioAttributes(int? Duration, string? Title, string? Performer, bool HasCover)
        {
            public static readonly AudioAttributes None = new(null, null, null, false);

            public static AudioAttributes From(Message message)
            {
                if (message.media is not MessageMediaDocument { document: TL.Document doc }) return None;
                var audio = doc.attributes?.OfType<DocumentAttributeAudio>().FirstOrDefault();
                if (audio == null) return None;
                return new AudioAttributes(
                    audio.duration > 0 ? audio.duration : null,
                    string.IsNullOrWhiteSpace(audio.title) ? null : audio.title.Trim(),
                    string.IsNullOrWhiteSpace(audio.performer) ? null : audio.performer.Trim(),
                    doc.thumbs != null && doc.thumbs.Length > 0);
            }
        }
    }
}

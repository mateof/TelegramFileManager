using TelegramDownloader.Data;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models.Persistence;

namespace TelegramDownloader.Services.Transfers
{
    /// <summary>
    /// Deletes from the channel the parts an upload sent and then abandoned
    /// (a split file canceled halfway, a task deleted before resuming, a file
    /// that changed before the resume). Only message ids the task recorded
    /// itself are considered, and never one that a file of the channel uses.
    /// </summary>
    public interface IUploadPartCleaner
    {
        /// <summary>
        /// Deletes the messages of <paramref name="messageIds"/> that no file of
        /// the channel uses. Never throws; returns how many were deleted.
        /// </summary>
        Task<int> DeleteUnusedAsync(string channelId, IEnumerable<int> messageIds, string reason);
    }

    public static class UploadPartCleanerExtensions
    {
        /// <summary>Deletes the parts recorded in <paramref name="progress"/> (see <see cref="IUploadPartCleaner.DeleteUnusedAsync"/>).</summary>
        public static Task<int> DeleteUnusedAsync(this IUploadPartCleaner cleaner, string channelId, PersistedUploadProgress progress, string reason)
        {
            if (cleaner == null || progress?.Parts == null || progress.Parts.Count == 0)
                return Task.FromResult(0);
            return cleaner.DeleteUnusedAsync(channelId, progress.Parts.Select(p => p.MessageId), reason);
        }
    }

    public sealed class UploadPartCleaner : IUploadPartCleaner
    {
        private readonly IDbService _db;
        private readonly ITelegramService _telegram;
        private readonly ILogger<UploadPartCleaner> _logger;

        public UploadPartCleaner(IDbService db, ITelegramService telegram, ILogger<UploadPartCleaner> logger)
        {
            _db = db;
            _telegram = telegram;
            _logger = logger;
        }

        public async Task<int> DeleteUnusedAsync(string channelId, IEnumerable<int> messageIds, string reason)
        {
            var ids = messageIds?.Where(id => id > 0).Distinct().ToList() ?? new List<int>();
            if (string.IsNullOrEmpty(channelId) || ids.Count == 0)
                return 0;
            try
            {
                var unused = new List<int>();
                foreach (int id in ids)
                {
                    // A file of the channel points at it (indexed after all, or
                    // reused): it is not an orphan.
                    if (!await _db.existItemByTelegramId(channelId, id))
                        unused.Add(id);
                }
                if (unused.Count == 0)
                    return 0;
                await _telegram.deleteFiles(channelId, unused);
                _logger.LogInformation("Deleted {Count} part(s) of an abandoned upload from channel {ChannelId} ({Reason}): {Ids}",
                    unused.Count, channelId, reason, string.Join(",", unused));
                return unused.Count;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not delete the parts of an abandoned upload from channel {ChannelId} ({Reason}): {Ids}",
                    channelId, reason, string.Join(",", ids));
                return 0;
            }
        }
    }
}

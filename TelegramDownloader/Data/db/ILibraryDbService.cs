using TelegramDownloader.Models;
using TelegramDownloader.Models.Library;

namespace TelegramDownloader.Data.db
{
    /// <summary>
    /// Storage of the media library (identified movies/series, their files and
    /// the playback progress). Lives in its own MongoDB database so the
    /// per-channel indexes are never touched.
    /// </summary>
    public interface ILibraryDbService
    {
        Task EnsureIndexes();

        // Channel indexes (read only)
        Task<List<string>> GetChannelDatabaseNames();
        /// <summary>The files of a channel index with one of these extensions (with the dot), and only the fields a scan needs.</summary>
        Task<List<BsonFileManagerModel>> GetChannelVideos(string channelId, IEnumerable<string> extensions);
        /// <summary>Folder paths of a channel index (<c>/Series/Breaking Bad/</c>), root excluded.</summary>
        Task<List<string>> GetChannelFolders(string channelId);
        Task<BsonFileManagerModel?> GetChannelFile(string channelId, string fileId);

        // Items
        Task<LibraryItem?> GetItem(string id);
        Task<List<LibraryItem>> GetItems(IEnumerable<string> ids);
        /// <summary>
        /// Every item, for the lists: without the extras (credits, videos, age
        /// ratings, recommendations). Never write these back with <see cref="UpsertItem"/>.
        /// </summary>
        Task<List<LibraryItem>> GetAllItems();
        Task<LibraryItem?> FindItemByProvider(string provider, string providerId, string? kind = null);
        Task<LibraryItem?> FindItemByExternalId(string key, string value, string? kind = null);
        Task UpsertItem(LibraryItem item);
        /// <summary>Items with one of these ids in <c>ExternalIds[key]</c>.</summary>
        Task<List<LibraryItem>> FindItemsByExternalIds(string key, IEnumerable<string> values, string? kind = null);
        /// <summary>Items where the person is in the cast or the crew.</summary>
        Task<List<LibraryItem>> FindItemsByPerson(string personId);
        /// <summary>Movies of a collection (saga).</summary>
        Task<List<LibraryItem>> FindItemsByCollection(string collectionId);
        /// <summary>Items whose extras are older than <paramref name="version"/>, at most <paramref name="limit"/>.</summary>
        Task<List<LibraryItem>> GetItemsNeedingExtras(int version, int limit);
        /// <summary>Stores the extras of an item (and its TMDB id) without touching anything else.</summary>
        Task UpdateItemExtras(LibraryItem item);
        /// <summary>Stores only the file count, episode count and channels of these items.</summary>
        Task UpdateItemCounts(IEnumerable<LibraryItem> items);
        Task DeleteItem(string id);

        // Episodes
        Task<List<LibraryEpisode>> GetEpisodes(string itemId);
        Task UpsertEpisodes(IEnumerable<LibraryEpisode> episodes);
        Task DeleteEpisodes(string itemId);

        // Files
        Task<LibraryFile?> GetFile(long channelId, string fileId);
        Task<List<LibraryFile>> GetFilesByChannel(long channelId);
        Task<List<LibraryFile>> GetFilesByItem(string itemId);
        Task<List<LibraryFile>> GetFilesByItems(IEnumerable<string> itemIds);
        Task<List<LibraryFile>> GetAllFiles();
        Task<List<LibraryFile>> GetFilesByStatus(string status);
        Task<Dictionary<string, int>> CountFilesByStatus();
        Task UpsertFile(LibraryFile file);
        Task UpsertFiles(IEnumerable<LibraryFile> files);
        Task DeleteFile(long channelId, string fileId);
        Task DeleteFiles(long channelId, IEnumerable<string> fileIds);
        Task<long> DeleteFilesByChannel(long channelId);
        /// <summary>The channels that have files in the library.</summary>
        Task<List<long>> GetFileChannelIds();

        // Watch state
        // Watch state, of one profile (a user; "default" is the administrator)
        Task<WatchState?> GetWatch(string profile, long channelId, string fileId);
        /// <summary>By file key ("{channelId}:{fileId}").</summary>
        Task<List<WatchState>> GetWatchMany(string profile, IEnumerable<string> keys);
        Task<List<WatchState>> GetWatchByItem(string profile, string itemId);
        Task<List<WatchState>> GetWatchByItems(string profile, IEnumerable<string> itemIds);
        Task<List<WatchState>> GetWatchInProgress(string profile);
        Task<List<WatchState>> GetWatchCompleted(string profile);
        Task UpsertWatch(WatchState state);
        Task DeleteWatch(string profile, long channelId, string fileId);
        /// <summary>The states of those files (by file key) in every profile.</summary>
        Task<List<WatchState>> GetWatchOfFilesAllProfiles(IEnumerable<string> keys);
        /// <summary>Removes everything a profile watched (its user was deleted).</summary>
        Task DeleteWatchProfile(string profile);

        // Lists of a profile ("Mi lista", own lists, smart lists)
        Task<List<LibraryList>> GetLists(string profile);
        Task<LibraryList?> GetList(string id);
        Task UpsertList(LibraryList list);
        Task DeleteList(string id);
        /// <summary>Removes every list of a profile (its user was deleted).</summary>
        Task DeleteListsOfProfile(string profile);

        // Scan state
        Task<LibraryScanState?> GetScanState();
        Task SaveScanState(LibraryScanState state);

        // Provider cache
        Task<string?> GetCached(string key);
        Task SetCached(string key, string json, TimeSpan ttl);
    }
}

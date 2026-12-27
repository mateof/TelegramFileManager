using MongoDB.Driver;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Persistence;
using TelegramDownloader.Models.FileSystem;

namespace TelegramDownloader.Data.db
{
    public interface IDbService
    {
        void ReinitializeConnection(string connectionString);
        Task<IClientSessionHandle> getSession();
        Task<BsonSharedInfoModel> InsertSharedInfo(BsonSharedInfoModel sim, string dbName = DbService.SHARED_DB_NAME, string collection = "info");
        Task<List<BsonSharedInfoModel>> getSharedInfoList(string dbName = DbService.SHARED_DB_NAME, string collection = "info", string? filter = null);
        Task<BsonSharedInfoModel> getSingleFile(string id, string dbName = DbService.SHARED_DB_NAME, string collection = "info");
        Task DeleteSharedCollection(string collectionId, string dbName = DbService.SHARED_DB_NAME);
        Task DeleteSharedInfo(string id, string dbName = DbService.SHARED_DB_NAME, string collection = "info");
        Task addBytesToFolder(string dbName, string folderId, long bytes, string collectionName = "directory", string? filterIdHint = null);
        Task checkAndSetDirectoryHasChild(string dbName, string id, string collectionName = "directory");
        Task<BsonFileManagerModel> copyItem(string dbName, string sourceId, FsEntry target, string targetPath, bool isFile, string collectionName = "directory");
        Task CreateDatabase(string dbName = "default", string collection = "directory", bool CreateDefaultEntry = true);
        Task<List<BsonFileManagerModel>> createEntry(string dbName, BsonFileManagerModel file, string collectionName = "directory", IClientSessionHandle? session = null);
        Task createEntries(string dbName, IReadOnlyList<BsonFileManagerModel> files, string collectionName = "directory");
        Task<BsonFileManagerModel> getRootFolder(string dbName, string collectionName = "directory");
        /// <summary>The root folder of the index, created when the channel has none yet.</summary>
        Task<BsonFileManagerModel> EnsureRootFolder(string dbName, string collectionName = "directory");
        Task createIndex(string dbName, string collectionName = "directory");
        /// <summary>Creates the channel indexes once per process (idempotent).</summary>
        Task EnsureIndexes(string dbName, string collectionName = "directory");
        /// <summary>Distinct sizes of the files of a channel that have a stored <c>XXHash</c>.</summary>
        Task<HashSet<long>> GetHashedFileSizes(string dbName, CancellationToken cancellationToken = default, string collectionName = "directory");
        /// <summary>Files of a channel whose stored <c>XXHash</c> is one of <paramref name="hashes"/>.</summary>
        Task<List<BsonFileManagerModel>> GetFilesByXxHashes(string dbName, IEnumerable<string> hashes, CancellationToken cancellationToken = default, string collectionName = "directory");
        Task deleteDatabase(string dbName = "default");
        Task deleteEntry(string dbName, string id, string collectionName = "directory");
        Task<bool> existItemByTelegramId(string dbName, int id, string collectionName = "directory");
        Task<List<BsonFileManagerModel>> getAllChildFilesInDirectory(string dbName, string path, string collectionName = "directory");
        Task<List<BsonFileManagerModel>> getAllChildFoldersInDirectory(string dbName, string parentId, string collectionName = "directory");
        Task<List<BsonFileManagerModel>> getAllDatabaseData(string dbName, string collectionName = "directory");
        Task<List<BsonFileManagerModel>> getAllFiles(string dbName, string collectionName = "directory");
        Task<List<string>> getAllFileNamesFromChannel(string dbName, string collectionName = "directory");
        Task<List<BsonFileManagerModel>> getAllFilesInDirectory(string dbName, string path, string collectionName = "directory");
        Task<List<BsonFileManagerModel>> getAllFilesInDirectoryById(string dbName, string idFolder, string collectionName = "directory");
        Task<List<BsonFileManagerModel>> getAllFilesInDirectoryPath(string dbName, string path, string collectionName = "directory");
        Task<List<BsonFileManagerModel>> getAllFilesInDirectoryPath2(string dbName, string path, string collectionName = "directory");
        Task<List<BsonFileManagerModel>> getAllFolders(string dbName, string? parentId = null, string collectionName = "directory");
        Task<List<BsonFileManagerModel>> getFoldersByParentId(string dbName, string? parentId, string collectionName = "directory");
        Task<List<BsonFileManagerModel>> getFilesByParentId(string dbName, string parentId, string collectionName = "directory");
        Task<BsonFileManagerModel?> getFolderByNameAndParentPath(string dbName, string folderName, string parentFilterPath, string collectionName = "directory");
        Task<List<int>> getAllIdsFromChannel(string dbName, string collectionName = "directory");
        /// <summary>Folder paths (<c>FilterPath</c>) that hold files of a topic of a group with topics, without duplicates.</summary>
        Task<List<string>> getTopicFolderPaths(string dbName, int topicId, string collectionName = "directory");

        /// <summary>Sets the topic of the indexed files of these messages (message id → topic id), where it differs.</summary>
        Task setFileTopics(string dbName, IReadOnlyDictionary<int, int> topicsByMessage, string collectionName = "directory");
        IMongoDatabase getDatabase(string dbName);
        Task<BsonFileManagerModel> getEntry(string dbName, string filterId, string name, string collectionName = "directory");
        Task<BsonFileManagerModel> getFileById(string dbName, string id, string collectionName = "directory");
        Task<BsonFileManagerModel> getFileByPath(string dbName, string path, string collectionName = "directory");
        BsonFileManagerModel getFileByPathSync(string dbName, string path, string collectionName = "directory");
        Task<List<BsonFileManagerModel>> getShareFolder(string dbName, string bsonId, string collectionName = "directory");
        Task<BsonFileManagerModel> getParentDirectory(string dbName, string filterPath, string collectionName = "directory");
        Task<BsonFileManagerModel> getParentDirectoryByPath(string dbName, string filterPath, string collectionName = "directory");
        /// <summary>Entries whose FilePath is a direct child of <paramref name="currentPath"/> (one indexed query).</summary>
        Task<List<BsonFileManagerModel>> getDirectChildrenByFilePathPrefix(string dbName, string currentPath, string collectionName = "directory");
        Task<GeneralConfig> LoadConfig();
        /// <summary>Web UI password and LAN bypass settings (own document, never part of a GeneralConfig save).</summary>
        Task<WebAuthSettings?> LoadWebAuth();
        Task SaveWebAuth(WebAuthSettings settings);
        Task<List<WebUser>> LoadWebUsers();
        Task SaveWebUser(WebUser user);
        Task DeleteWebUser(string id);
        Task resetDatabase(string dbName = "default");
        Task resetCollection(string dbName = "default", string collection = "directory", IClientSessionHandle? session = null);
        Task SaveConfig(GeneralConfig gc);
        Task<List<BsonFileManagerModel>> Search(string dbName, string path, string searchText, string collectionName = "directory");
        /// <summary>Id, name and type of every file (not folders) of a channel, for the in-memory search index.</summary>
        Task<List<ChannelFileNameEntry>> GetFileNameEntries(string dbName, CancellationToken cancellationToken = default, string collectionName = "directory");
        /// <summary>Full documents for the given ids (one $in query). Unknown ids are ignored.</summary>
        Task<List<BsonFileManagerModel>> GetFilesByIds(string dbName, IEnumerable<string> ids, CancellationToken cancellationToken = default, string collectionName = "directory");
        Task setDirectoryHasChild(string dbName, string id, string collectionName = "directory", bool hasChild = true);
        Task subBytesToFolder(string dbName, string folderId, long bytes, string collectionName = "directory", string? filterIdHint = null);
        Task<BsonFileManagerModel> toBasonFile(string Path, string FolderName, FsEntry ParentFolder);
        void updateAllPathFiles(string dbName, string oldPath, string newPath, string collectionName = "directory");
        Task<BsonFileManagerModel> updateName(string dbName, string id, string newName, string oldName, bool isFile, string filePath, string collectionName = "directory");

        // Task persistence operations
        Task<PersistedTaskModel> SaveTask(PersistedTaskModel task);
        Task<PersistedTaskModel> UpdateTask(PersistedTaskModel task);
        Task UpdateTaskProgress(string internalId, long transmitted, int progress, StateTask state);
        Task UpdateTaskState(string internalId, StateTask state);
        Task DeleteTask(string internalId);
        Task<List<PersistedTaskModel>> GetAllPendingTasks();
        Task<PersistedTaskModel> GetTaskByInternalId(string internalId);
        Task MarkTaskAsError(string internalId, string errorMessage);
        Task CleanupStaleTasks(int maxAgeDays = 7);
        Task ClearAllTasks();

        // Maintenance operations
        Task<List<string>> GetAllChannelDatabaseNames();
        Task<DatabaseStats> GetDatabaseStats(string dbName);
        Task<FilterPathAnalysisResult> AnalyzeFilterPaths(string dbName, string collectionName = "directory");
        Task<int> RepairFilterPaths(string dbName, string collectionName = "directory");

        // Playlist operations
        Task<PlaylistModel> CreatePlaylist(PlaylistModel playlist);
        Task<List<PlaylistModel>> GetAllPlaylists();
        Task<PlaylistModel?> GetPlaylistById(string id);
        Task UpdatePlaylist(PlaylistModel playlist);
        Task DeletePlaylist(string id);
        Task AddTrackToPlaylist(string playlistId, PlaylistTrackModel track);
        /// <summary>
        /// Appends several tracks to a playlist in a single update. Order values continue
        /// after the current tracks; callers are expected to have removed duplicates.
        /// </summary>
        Task AddTracksToPlaylist(string playlistId, List<PlaylistTrackModel> tracks);
        Task RemoveTrackFromPlaylist(string playlistId, string fileId);
        Task ReorderPlaylistTracks(string playlistId, List<string> orderedFileIds);
    }

    public class DatabaseStats
    {
        public long SizeInBytes { get; set; }
        public long DocumentCount { get; set; }
        public DateTime? CreatedAt { get; set; }
        public DateTime? LastModified { get; set; }
    }

    public class FilterPathAnalysisResult
    {
        public string DatabaseName { get; set; } = "";
        public int TotalItems { get; set; }
        public int ItemsWithIssues { get; set; }
        public int FilterPathIssues { get; set; }
        public int FilterIdIssues { get; set; }
        public int FilePathIssues { get; set; }
        public string? Error { get; set; }
        public bool HasIssues => ItemsWithIssues > 0;
        public bool IsSelected { get; set; }
        public bool IsAnalyzed { get; set; }
        public bool IsRepairing { get; set; }
        public bool IsRepaired { get; set; }
        public int RepairedCount { get; set; }
    }
}
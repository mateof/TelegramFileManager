using MongoDB.Driver;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Library;

namespace TelegramDownloader.Data.db
{
    public class LibraryDbService : ILibraryDbService
    {
        public const string DB_NAME = "TFM-LIBRARY";
        private const string ITEMS = "items";
        private const string EPISODES = "episodes";
        private const string FILES = "files";
        private const string WATCH = "watch";
        private const string SCAN = "scan";
        private const string CACHE = "provider_cache";
        private const string LISTS = "lists";

        private readonly IDbService _db;
        private readonly ILogger<LibraryDbService> _logger;

        public LibraryDbService(IDbService db, ILogger<LibraryDbService> logger)
        {
            _db = db;
            _logger = logger;
        }

        // The IDbService client can be re-created after setup, so the database
        // handle is resolved on every call instead of being cached.
        private IMongoDatabase Db => _db.getDatabase(DB_NAME);
        private IMongoCollection<LibraryItem> Items => Db.GetCollection<LibraryItem>(ITEMS);
        private IMongoCollection<LibraryEpisode> Episodes => Db.GetCollection<LibraryEpisode>(EPISODES);
        private IMongoCollection<LibraryFile> Files => Db.GetCollection<LibraryFile>(FILES);
        private IMongoCollection<WatchState> Watch => Db.GetCollection<WatchState>(WATCH);
        private IMongoCollection<LibraryScanState> Scan => Db.GetCollection<LibraryScanState>(SCAN);
        private IMongoCollection<ProviderCacheEntry> Cache => Db.GetCollection<ProviderCacheEntry>(CACHE);
        private IMongoCollection<LibraryList> Lists => Db.GetCollection<LibraryList>(LISTS);

        public async Task EnsureIndexes()
        {
            try
            {
                await Items.Indexes.CreateManyAsync(new[]
                {
                    new CreateIndexModel<LibraryItem>(Builders<LibraryItem>.IndexKeys.Ascending(x => x.Provider).Ascending(x => x.ProviderId), new CreateIndexOptions { Name = "provider" }),
                    new CreateIndexModel<LibraryItem>(Builders<LibraryItem>.IndexKeys.Ascending(x => x.Kind).Ascending(x => x.SortTitle), new CreateIndexOptions { Name = "kind_title" }),
                    new CreateIndexModel<LibraryItem>(Builders<LibraryItem>.IndexKeys.Ascending("ExternalIds.imdb"), new CreateIndexOptions { Name = "external_imdb", Sparse = true }),
                    new CreateIndexModel<LibraryItem>(Builders<LibraryItem>.IndexKeys.Ascending("ExternalIds.tmdb"), new CreateIndexOptions { Name = "external_tmdb", Sparse = true }),
                    new CreateIndexModel<LibraryItem>(Builders<LibraryItem>.IndexKeys.Ascending("Credits.PersonId"), new CreateIndexOptions { Name = "credits_person" }),
                    new CreateIndexModel<LibraryItem>(Builders<LibraryItem>.IndexKeys.Ascending("Collection.Id"), new CreateIndexOptions { Name = "collection", Sparse = true }),
                    new CreateIndexModel<LibraryItem>(Builders<LibraryItem>.IndexKeys.Ascending(x => x.ExtrasVersion), new CreateIndexOptions { Name = "extras_version" })
                });
                await Episodes.Indexes.CreateOneAsync(new CreateIndexModel<LibraryEpisode>(
                    Builders<LibraryEpisode>.IndexKeys.Ascending(x => x.ItemId).Ascending(x => x.Season).Ascending(x => x.Number),
                    new CreateIndexOptions { Name = "item_season_number", Unique = true }));
                await Files.Indexes.CreateManyAsync(new[]
                {
                    new CreateIndexModel<LibraryFile>(Builders<LibraryFile>.IndexKeys.Ascending(x => x.ChannelId).Ascending(x => x.FileId), new CreateIndexOptions { Name = "channel_file", Unique = true }),
                    new CreateIndexModel<LibraryFile>(Builders<LibraryFile>.IndexKeys.Ascending(x => x.ItemId), new CreateIndexOptions { Name = "item" }),
                    new CreateIndexModel<LibraryFile>(Builders<LibraryFile>.IndexKeys.Ascending(x => x.Status), new CreateIndexOptions { Name = "status" })
                });
                await Watch.Indexes.CreateManyAsync(new[]
                {
                    new CreateIndexModel<WatchState>(Builders<WatchState>.IndexKeys.Ascending(x => x.ItemId), new CreateIndexOptions { Name = "item" }),
                    new CreateIndexModel<WatchState>(Builders<WatchState>.IndexKeys.Descending(x => x.LastPlayedAt), new CreateIndexOptions { Name = "last_played" }),
                    new CreateIndexModel<WatchState>(Builders<WatchState>.IndexKeys.Ascending(x => x.FileId), new CreateIndexOptions { Name = "file" }),
                    new CreateIndexModel<WatchState>(Builders<WatchState>.IndexKeys.Ascending(x => x.Profile), new CreateIndexOptions { Name = "profile" })
                });
                await Lists.Indexes.CreateOneAsync(new CreateIndexModel<LibraryList>(
                    Builders<LibraryList>.IndexKeys.Ascending(x => x.Profile).Ascending(x => x.Order), new CreateIndexOptions { Name = "profile_order" }));
                await Cache.Indexes.CreateOneAsync(new CreateIndexModel<ProviderCacheEntry>(
                    Builders<ProviderCacheEntry>.IndexKeys.Ascending(x => x.ExpiresAt),
                    new CreateIndexOptions { Name = "ttl", ExpireAfter = TimeSpan.Zero }));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not create the library indexes");
            }
        }

        #region Channel indexes

        public Task<List<string>> GetChannelDatabaseNames() => _db.GetAllChannelDatabaseNames();

        public async Task<List<BsonFileManagerModel>> GetChannelVideos(string channelId, IEnumerable<string> extensions)
        {
            var col = _db.getDatabase(channelId).GetCollection<BsonFileManagerModel>("directory");
            return await col.Find(VideosFilter(extensions)).Project<BsonFileManagerModel>(ScanFields).ToListAsync();
        }

        /// <summary>Files by extension, in any case and with or without the dot.</summary>
        public static FilterDefinition<BsonFileManagerModel> VideosFilter(IEnumerable<string> extensions)
        {
            var names = string.Join("|", extensions.Select(e => System.Text.RegularExpressions.Regex.Escape(e.TrimStart('.'))));
            var f = Builders<BsonFileManagerModel>.Filter;
            return f.Eq(x => x.IsFile, true) & f.Regex(x => x.Type, new MongoDB.Bson.BsonRegularExpression($"^\\.?({names})$", "i"));
        }

        /// <summary>What a scan reads of every file; the rest (hashes, part lists...) stays in the database.</summary>
        public static readonly ProjectionDefinition<BsonFileManagerModel> ScanFields = Builders<BsonFileManagerModel>.Projection
            .Include(x => x.Id).Include(x => x.Name).Include(x => x.IsFile).Include(x => x.Type).Include(x => x.FilterPath)
            .Include(x => x.Size).Include(x => x.DateCreated).Include(x => x.MessageId).Include(x => x.isSplit).Include(x => x.TopicId);

        public async Task<List<string>> GetChannelFolders(string channelId)
        {
            var col = _db.getDatabase(channelId).GetCollection<BsonFileManagerModel>("directory");
            var folders = await col.Find(Builders<BsonFileManagerModel>.Filter.Eq(x => x.IsFile, false)).ToListAsync();
            return folders
                .Where(f => !string.IsNullOrEmpty(f.Name) && !(string.IsNullOrEmpty(f.FilterPath) && string.IsNullOrEmpty(f.FilePath)))
                .Select(f => Services.Library.LibraryFolderRules.Normalize((f.FilterPath ?? "/") + f.Name))
                .Distinct()
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public async Task<BsonFileManagerModel?> GetChannelFile(string channelId, string fileId)
        {
            try
            {
                return await _db.getFileById(channelId, fileId);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "File {FileId} of channel {ChannelId} could not be read", fileId, channelId);
                return null;
            }
        }

        #endregion

        #region Items

        public Task<LibraryItem?> GetItem(string id) =>
            Items.Find(x => x.Id == id).FirstOrDefaultAsync()!;

        public async Task<List<LibraryItem>> GetItems(IEnumerable<string> ids)
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return new List<LibraryItem>();
            return await Items.Find(Builders<LibraryItem>.Filter.In(x => x.Id, list)).ToListAsync();
        }

        /// <summary>What the lists of items leave out: the extras only the detail of a title shows.</summary>
        private static readonly ProjectionDefinition<LibraryItem> WithoutExtras = Builders<LibraryItem>.Projection
            .Exclude(x => x.Credits).Exclude(x => x.Videos).Exclude(x => x.Certifications).Exclude(x => x.Recommendations);

        public Task<List<LibraryItem>> GetAllItems() =>
            Items.Find(FilterDefinition<LibraryItem>.Empty).Project<LibraryItem>(WithoutExtras).ToListAsync();

        public static FilterDefinition<LibraryItem> WithKind(FilterDefinition<LibraryItem> filter, string? kind) =>
            kind == null ? filter : filter & Builders<LibraryItem>.Filter.Eq(x => x.Kind, kind);

        public Task<LibraryItem?> FindItemByProvider(string provider, string providerId, string? kind = null) =>
            Items.Find(WithKind(Builders<LibraryItem>.Filter.Where(x => x.Provider == provider && x.ProviderId == providerId), kind)).FirstOrDefaultAsync()!;

        public Task<LibraryItem?> FindItemByExternalId(string key, string value, string? kind = null) =>
            Items.Find(WithKind(Builders<LibraryItem>.Filter.Eq($"ExternalIds.{key}", value), kind)).FirstOrDefaultAsync()!;

        public Task UpsertItem(LibraryItem item) =>
            Items.ReplaceOneAsync(x => x.Id == item.Id, item, new ReplaceOptions { IsUpsert = true });

        public async Task<List<LibraryItem>> FindItemsByExternalIds(string key, IEnumerable<string> values, string? kind = null)
        {
            var list = values.Distinct().ToList();
            if (list.Count == 0) return new List<LibraryItem>();
            return await Items.Find(WithKind(Builders<LibraryItem>.Filter.In($"ExternalIds.{key}", list), kind)).ToListAsync();
        }

        public Task<List<LibraryItem>> FindItemsByPerson(string personId) =>
            Items.Find(Builders<LibraryItem>.Filter.Eq("Credits.PersonId", personId)).ToListAsync();

        public Task<List<LibraryItem>> FindItemsByCollection(string collectionId) =>
            Items.Find(Builders<LibraryItem>.Filter.Eq("Collection.Id", collectionId)).ToListAsync();

        /// <summary>Items stored before the extras existed have no <c>ExtrasVersion</c>, which <c>$lt</c> does not match.</summary>
        public static FilterDefinition<LibraryItem> NeedsExtras(int version) =>
            Builders<LibraryItem>.Filter.Lt(x => x.ExtrasVersion, version) | Builders<LibraryItem>.Filter.Exists(x => x.ExtrasVersion, false);

        public Task<List<LibraryItem>> GetItemsNeedingExtras(int version, int limit) =>
            Items.Find(NeedsExtras(version)).Limit(limit).ToListAsync();

        public Task UpdateItemExtras(LibraryItem item)
        {
            var update = Builders<LibraryItem>.Update
                .Set(x => x.Credits, item.Credits)
                .Set(x => x.Videos, item.Videos)
                .Set(x => x.Collection, item.Collection)
                .Set(x => x.Recommendations, item.Recommendations)
                .Set(x => x.Certifications, item.Certifications)
                .Set(x => x.ExtrasVersion, item.ExtrasVersion);
            if (item.ExternalIds.TryGetValue("tmdb", out var tmdb))
                update = update.Set("ExternalIds.tmdb", tmdb);
            return Items.UpdateOneAsync(x => x.Id == item.Id, update);
        }

        public Task UpdateItemCounts(IEnumerable<LibraryItem> items)
        {
            var writes = items.Select(item => (WriteModel<LibraryItem>)new UpdateOneModel<LibraryItem>(
                Builders<LibraryItem>.Filter.Eq(x => x.Id, item.Id),
                Builders<LibraryItem>.Update
                    .Set(x => x.FileCount, item.FileCount)
                    .Set(x => x.EpisodeCount, item.EpisodeCount)
                    .Set(x => x.ChannelIds, item.ChannelIds)
                    .Set(x => x.DocumentaryByRule, item.DocumentaryByRule))).ToList();
            return writes.Count == 0 ? Task.CompletedTask : Items.BulkWriteAsync(writes, new BulkWriteOptions { IsOrdered = false });
        }

        public async Task DeleteItem(string id)
        {
            await Items.DeleteOneAsync(x => x.Id == id);
            await Episodes.DeleteManyAsync(x => x.ItemId == id);
        }

        #endregion

        #region Episodes

        public Task<List<LibraryEpisode>> GetEpisodes(string itemId) =>
            Episodes.Find(x => x.ItemId == itemId).SortBy(x => x.Season).ThenBy(x => x.Number).ToListAsync();

        public async Task UpsertEpisodes(IEnumerable<LibraryEpisode> episodes)
        {
            var writes = new List<WriteModel<LibraryEpisode>>();
            foreach (var e in episodes)
            {
                var filter = Builders<LibraryEpisode>.Filter.Where(x => x.ItemId == e.ItemId && x.Season == e.Season && x.Number == e.Number);
                var update = Builders<LibraryEpisode>.Update
                    .Set(x => x.Title, e.Title)
                    .Set(x => x.Overview, e.Overview)
                    .Set(x => x.StillUrl, e.StillUrl)
                    .Set(x => x.AirDate, e.AirDate)
                    .Set(x => x.Runtime, e.Runtime)
                    .Set(x => x.Rating, e.Rating)
                    .SetOnInsert(x => x.Id, e.Id)
                    .SetOnInsert(x => x.ItemId, e.ItemId)
                    .SetOnInsert(x => x.Season, e.Season)
                    .SetOnInsert(x => x.Number, e.Number);
                writes.Add(new UpdateOneModel<LibraryEpisode>(filter, update) { IsUpsert = true });
            }
            if (writes.Count > 0)
                await Episodes.BulkWriteAsync(writes);
        }

        public Task DeleteEpisodes(string itemId) => Episodes.DeleteManyAsync(x => x.ItemId == itemId);

        #endregion

        #region Files

        public Task<LibraryFile?> GetFile(long channelId, string fileId) =>
            Files.Find(x => x.ChannelId == channelId && x.FileId == fileId).FirstOrDefaultAsync()!;

        public Task<List<LibraryFile>> GetFilesByChannel(long channelId) =>
            Files.Find(x => x.ChannelId == channelId).ToListAsync();

        public Task<List<LibraryFile>> GetFilesByItem(string itemId) =>
            Files.Find(x => x.ItemId == itemId).ToListAsync();

        public async Task<List<LibraryFile>> GetFilesByItems(IEnumerable<string> itemIds)
        {
            var list = itemIds.Distinct().ToList();
            if (list.Count == 0) return new List<LibraryFile>();
            return await Files.Find(Builders<LibraryFile>.Filter.In(x => x.ItemId, list)).ToListAsync();
        }

        public Task<List<LibraryFile>> GetAllFiles() => Files.Find(FilterDefinition<LibraryFile>.Empty).ToListAsync();

        public Task<List<LibraryFile>> GetFilesByStatus(string status) =>
            Files.Find(x => x.Status == status).ToListAsync();

        public async Task<Dictionary<string, int>> CountFilesByStatus()
        {
            var result = new Dictionary<string, int>();
            var groups = await Files.Aggregate()
                .Group(x => x.Status, g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync();
            foreach (var g in groups)
                result[g.Status ?? string.Empty] = g.Count;
            return result;
        }

        public Task UpsertFile(LibraryFile file) =>
            Files.ReplaceOneAsync(x => x.ChannelId == file.ChannelId && x.FileId == file.FileId, file, new ReplaceOptions { IsUpsert = true });

        public Task UpsertFiles(IEnumerable<LibraryFile> files)
        {
            var writes = files.Select(file => (WriteModel<LibraryFile>)new ReplaceOneModel<LibraryFile>(
                Builders<LibraryFile>.Filter.Where(x => x.ChannelId == file.ChannelId && x.FileId == file.FileId), file)
            { IsUpsert = true }).ToList();
            return writes.Count == 0 ? Task.CompletedTask : Files.BulkWriteAsync(writes, new BulkWriteOptions { IsOrdered = false });
        }

        public Task DeleteFile(long channelId, string fileId) =>
            Files.DeleteOneAsync(x => x.ChannelId == channelId && x.FileId == fileId);

        public async Task DeleteFiles(long channelId, IEnumerable<string> fileIds)
        {
            foreach (var ids in fileIds.Chunk(1000))
                await Files.DeleteManyAsync(Builders<LibraryFile>.Filter.Eq(x => x.ChannelId, channelId) & Builders<LibraryFile>.Filter.In(x => x.FileId, ids));
        }

        public async Task<long> DeleteFilesByChannel(long channelId)
        {
            var r = await Files.DeleteManyAsync(x => x.ChannelId == channelId);
            return r.DeletedCount;
        }

        public async Task<List<long>> GetFileChannelIds() =>
            await (await Files.DistinctAsync(x => x.ChannelId, FilterDefinition<LibraryFile>.Empty)).ToListAsync();

        #endregion

        #region Watch

        /// <summary>The states of a profile. Those saved before there were users have no profile: the administrator's.</summary>
        private static FilterDefinition<WatchState> OfProfile(string profile)
        {
            var f = Builders<WatchState>.Filter;
            return profile == "default"
                ? f.Or(f.Eq(x => x.Profile, profile), f.Exists(x => x.Profile, false), f.Eq(x => x.Profile, null))
                : f.Eq(x => x.Profile, profile);
        }

        public Task<WatchState?> GetWatch(string profile, long channelId, string fileId) =>
            Watch.Find(x => x.Id == WatchState.IdOf(profile, channelId, fileId)).FirstOrDefaultAsync()!;

        public async Task<List<WatchState>> GetWatchMany(string profile, IEnumerable<string> keys)
        {
            var ids = keys.Distinct().Select(k => profile == "default" ? k : $"{profile}/{k}").ToList();
            if (ids.Count == 0) return new List<WatchState>();
            return await Watch.Find(Builders<WatchState>.Filter.In(x => x.Id, ids)).ToListAsync();
        }

        public Task<List<WatchState>> GetWatchByItem(string profile, string itemId) =>
            Watch.Find(OfProfile(profile) & Builders<WatchState>.Filter.Eq(x => x.ItemId, itemId)).ToListAsync();

        public async Task<List<WatchState>> GetWatchByItems(string profile, IEnumerable<string> itemIds)
        {
            var list = itemIds.Distinct().ToList();
            if (list.Count == 0) return new List<WatchState>();
            return await Watch.Find(OfProfile(profile) & Builders<WatchState>.Filter.In(x => x.ItemId, list)).ToListAsync();
        }

        public Task<List<WatchState>> GetWatchInProgress(string profile) =>
            Watch.Find(OfProfile(profile) & Builders<WatchState>.Filter.Where(x => !x.Completed && x.PositionMs > 0))
                .SortByDescending(x => x.LastPlayedAt).ToListAsync();

        public Task<List<WatchState>> GetWatchCompleted(string profile) =>
            Watch.Find(OfProfile(profile) & Builders<WatchState>.Filter.Where(x => x.Completed))
                .SortByDescending(x => x.LastPlayedAt).ToListAsync();

        public Task UpsertWatch(WatchState state) =>
            Watch.ReplaceOneAsync(x => x.Id == state.Id, state, new ReplaceOptions { IsUpsert = true });

        public Task DeleteWatch(string profile, long channelId, string fileId) =>
            Watch.DeleteOneAsync(x => x.Id == WatchState.IdOf(profile, channelId, fileId));

        public async Task<List<WatchState>> GetWatchOfFilesAllProfiles(IEnumerable<string> keys)
        {
            var set = keys.ToHashSet();
            if (set.Count == 0) return new List<WatchState>();
            // By file id (unique enough), then exactly by channel and file.
            var fileIds = set.Select(k => k[(k.IndexOf(':') + 1)..]).Distinct().ToList();
            var found = await Watch.Find(Builders<WatchState>.Filter.In(x => x.FileId, fileIds)).ToListAsync();
            return found.Where(w => set.Contains(LibraryFile.KeyOf(w.ChannelId, w.FileId))).ToList();
        }

        public Task<List<LibraryList>> GetLists(string profile) =>
            Lists.Find(x => x.Profile == profile).SortBy(x => x.Order).ThenBy(x => x.CreatedAt).ToListAsync();

        public Task<LibraryList?> GetList(string id) => Lists.Find(x => x.Id == id).FirstOrDefaultAsync()!;

        public Task UpsertList(LibraryList list) =>
            Lists.ReplaceOneAsync(x => x.Id == list.Id, list, new ReplaceOptions { IsUpsert = true });

        public Task DeleteList(string id) => Lists.DeleteOneAsync(x => x.Id == id);

        public Task DeleteListsOfProfile(string profile) => Lists.DeleteManyAsync(x => x.Profile == profile);

        public Task DeleteWatchProfile(string profile) =>
            profile == "default" ? Task.CompletedTask : Watch.DeleteManyAsync(x => x.Profile == profile);

        #endregion

        #region Scan state and cache

        public Task<LibraryScanState?> GetScanState() =>
            Scan.Find(x => x.Id == LibraryScanState.SingletonId).FirstOrDefaultAsync()!;

        public Task SaveScanState(LibraryScanState state) =>
            Scan.ReplaceOneAsync(x => x.Id == state.Id, state, new ReplaceOptions { IsUpsert = true });

        public async Task<string?> GetCached(string key)
        {
            var entry = await Cache.Find(x => x.Id == key).FirstOrDefaultAsync();
            if (entry == null || entry.ExpiresAt < DateTime.UtcNow) return null;
            return entry.Json;
        }

        public Task SetCached(string key, string json, TimeSpan ttl) =>
            Cache.ReplaceOneAsync(x => x.Id == key,
                new ProviderCacheEntry { Id = key, Json = json, ExpiresAt = DateTime.UtcNow.Add(ttl) },
                new ReplaceOptions { IsUpsert = true });

        #endregion
    }
}

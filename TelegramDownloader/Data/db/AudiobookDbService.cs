using MongoDB.Driver;
using TelegramDownloader.Models.Audiobooks;

namespace TelegramDownloader.Data.db
{
    public interface IAudiobookDbService
    {
        Task EnsureIndexes();

        Task<Audiobook?> GetBook(string id);
        Task<List<Audiobook>> GetBooks(IEnumerable<string> ids);
        Task<List<Audiobook>> GetAllBooks();
        Task<List<Audiobook>> GetBooksByChannel(long channelId);
        Task UpsertBook(Audiobook book);
        Task DeleteBooks(IEnumerable<string> ids);
        /// <summary>The channels that have audiobooks.</summary>
        Task<List<long>> GetBookChannelIds();

        Task<AudiobookProgress?> GetProgress(string bookId);
        Task<List<AudiobookProgress>> GetAllProgress();
        Task UpsertProgress(AudiobookProgress progress);
        Task DeleteProgress(string bookId);

        Task<AudiobookScanState?> GetScanState();
        Task SaveScanState(AudiobookScanState state);
    }

    /// <summary>Audiobooks, their listening progress and the scan state, in the library database.</summary>
    public class AudiobookDbService : IAudiobookDbService
    {
        private const string BOOKS = "audiobooks";
        private const string PROGRESS = "audiobook_progress";
        private const string SCAN = "audiobook_scan";

        private readonly IDbService _db;
        private readonly ILogger<AudiobookDbService> _logger;

        public AudiobookDbService(IDbService db, ILogger<AudiobookDbService> logger)
        {
            _db = db;
            _logger = logger;
        }

        // Resolved on every call: the client can be re-created after setup
        private IMongoDatabase Db => _db.getDatabase(LibraryDbService.DB_NAME);
        private IMongoCollection<Audiobook> Books => Db.GetCollection<Audiobook>(BOOKS);
        private IMongoCollection<AudiobookProgress> Progress => Db.GetCollection<AudiobookProgress>(PROGRESS);
        private IMongoCollection<AudiobookScanState> Scan => Db.GetCollection<AudiobookScanState>(SCAN);

        public async Task EnsureIndexes()
        {
            try
            {
                await Books.Indexes.CreateManyAsync(new[]
                {
                    new CreateIndexModel<Audiobook>(Builders<Audiobook>.IndexKeys.Ascending(x => x.GroupKey), new CreateIndexOptions { Name = "group", Unique = true }),
                    new CreateIndexModel<Audiobook>(Builders<Audiobook>.IndexKeys.Ascending(x => x.ChannelId), new CreateIndexOptions { Name = "channel" }),
                    new CreateIndexModel<Audiobook>(Builders<Audiobook>.IndexKeys.Ascending(x => x.SortTitle), new CreateIndexOptions { Name = "title" })
                });
                await Progress.Indexes.CreateOneAsync(new CreateIndexModel<AudiobookProgress>(
                    Builders<AudiobookProgress>.IndexKeys.Descending(x => x.LastPlayedAt), new CreateIndexOptions { Name = "last_played" }));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not create the audiobook indexes");
            }
        }

        public Task<Audiobook?> GetBook(string id) => Books.Find(x => x.Id == id).FirstOrDefaultAsync()!;

        public async Task<List<Audiobook>> GetBooks(IEnumerable<string> ids)
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return new List<Audiobook>();
            return await Books.Find(Builders<Audiobook>.Filter.In(x => x.Id, list)).ToListAsync();
        }

        public Task<List<Audiobook>> GetAllBooks() => Books.Find(FilterDefinition<Audiobook>.Empty).ToListAsync();

        public Task<List<Audiobook>> GetBooksByChannel(long channelId) => Books.Find(x => x.ChannelId == channelId).ToListAsync();

        public Task UpsertBook(Audiobook book) =>
            Books.ReplaceOneAsync(x => x.Id == book.Id, book, new ReplaceOptions { IsUpsert = true });

        public async Task<List<long>> GetBookChannelIds() =>
            await (await Books.DistinctAsync(x => x.ChannelId, FilterDefinition<Audiobook>.Empty)).ToListAsync();

        public async Task DeleteBooks(IEnumerable<string> ids)
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return;
            await Books.DeleteManyAsync(Builders<Audiobook>.Filter.In(x => x.Id, list));
        }

        public Task<AudiobookProgress?> GetProgress(string bookId) => Progress.Find(x => x.Id == bookId).FirstOrDefaultAsync()!;

        public Task<List<AudiobookProgress>> GetAllProgress() => Progress.Find(FilterDefinition<AudiobookProgress>.Empty).ToListAsync();

        public Task UpsertProgress(AudiobookProgress progress) =>
            Progress.ReplaceOneAsync(x => x.Id == progress.Id, progress, new ReplaceOptions { IsUpsert = true });

        public Task DeleteProgress(string bookId) => Progress.DeleteOneAsync(x => x.Id == bookId);

        public Task<AudiobookScanState?> GetScanState() =>
            Scan.Find(x => x.Id == AudiobookScanState.SingletonId).FirstOrDefaultAsync()!;

        public Task SaveScanState(AudiobookScanState state) =>
            Scan.ReplaceOneAsync(x => x.Id == AudiobookScanState.SingletonId, state, new ReplaceOptions { IsUpsert = true });
    }
}

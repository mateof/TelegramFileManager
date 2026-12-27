using MongoDB.Driver;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.FileSystem;

namespace TelegramDownloader.Services.Api
{
    /// <summary>
    /// Translates between the paths a REST client uses and the two path spaces
    /// the channel index stores.
    ///
    /// Every indexed entry carries:
    /// <list type="bullet">
    /// <item><c>FilterPath</c> - the folder it lives in, ending with <c>/</c> (<c>/music/rock/</c>).</item>
    /// <item><c>FilePath</c> - its own full path, without a trailing slash (<c>/music/rock/song.mp3</c>).</item>
    /// </list>
    /// The root document is special: it is named <c>Files</c> and has all three
    /// path fields empty, while its children use <c>/</c> as their folder path.
    /// </summary>
    public class ChannelFolderResolver
    {
        private readonly IDbService _db;

        public ChannelFolderResolver(IDbService db)
        {
            _db = db;
        }

        /// <summary>Normalises a client-supplied folder path to the stored form.</summary>
        public static string NormalizeFolderPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "/";
            var p = path.Replace("\\", "/").Trim();
            if (!p.StartsWith('/')) p = "/" + p;
            if (!p.EndsWith('/')) p += "/";
            while (p.Contains("//")) p = p.Replace("//", "/");
            return p;
        }

        /// <summary>
        /// Resolves the folder addressed by an id or a path. Returns the root
        /// document when neither is supplied.
        /// </summary>
        public async Task<BsonFileManagerModel?> ResolveFolder(string channelId, string? folderId, string? path, string? collectionId = null)
        {
            if (!string.IsNullOrWhiteSpace(folderId))
            {
                var byId = await _db.getFileById(channelId, folderId, collectionId ?? "directory");
                if (byId != null && !byId.IsFile) return byId;
                return byId; // caller decides how to treat a file id
            }

            var folderPath = NormalizeFolderPath(path);
            if (folderPath == "/")
            {
                var root = await _db.getRootFolder(channelId, collectionId ?? "directory");
                if (root != null || collectionId == null) return root;

                // A collection made from a sub-folder share keeps that folder's
                // name on its root document instead of "Files".
                return await _db.getDatabase(channelId)
                    .GetCollection<BsonFileManagerModel>(collectionId)
                    .Find(x => !x.IsFile && (x.ParentId == "" || x.ParentId == null) && (x.FilePath == "" || x.FilePath == null))
                    .FirstOrDefaultAsync();
            }

            // A folder's own FilePath has no trailing slash.
            return await _db.getFileByPath(channelId, folderPath.TrimEnd('/'), collectionId ?? "directory");
        }

        /// <summary>
        /// Folder path used by the children of <paramref name="folder"/>, i.e.
        /// the value stored in their <c>FilterPath</c>.
        /// </summary>
        public static string ChildFolderPath(BsonFileManagerModel folder)
        {
            if (string.IsNullOrEmpty(folder.FilePath)) return "/";
            return folder.FilePath.EndsWith('/') ? folder.FilePath : folder.FilePath + "/";
        }

        /// <summary>
        /// Value to pass as the <c>path</c> argument when creating a child of
        /// <paramref name="folder"/>.
        /// </summary>
        public static string CreateChildPath(BsonFileManagerModel folder) =>
            string.IsNullOrEmpty(folder.FilePath) ? "/" : folder.FilePath;

        /// <summary>Lists the direct children of a folder.</summary>
        public async Task<List<BsonFileManagerModel>> ListChildren(string channelId, BsonFileManagerModel folder, string? collectionId = null)
        {
            var childPath = ChildFolderPath(folder);
            var items = await _db.getAllFilesInDirectoryPath(channelId, childPath, collectionId ?? "directory");
            return items ?? new List<BsonFileManagerModel>();
        }

        /// <summary>
        /// Keeps what belongs to a topic of a group with topics: its files, and
        /// the folders that hold any of them at any depth.
        /// </summary>
        public async Task<List<BsonFileManagerModel>> OnlyTopic(string channelId, List<BsonFileManagerModel> entries, int topicId, string? collectionId = null) =>
            OnlyTopic(entries, topicId, await _db.getTopicFolderPaths(channelId, topicId, collectionId ?? "directory"));

        /// <param name="entries">Entries to filter.</param>
        /// <param name="topicId">Topic to keep.</param>
        /// <param name="topicFolders">Folder paths that directly hold files of the topic.</param>
        public static List<BsonFileManagerModel> OnlyTopic(List<BsonFileManagerModel> entries, int topicId, IEnumerable<string> topicFolders)
        {
            // Every folder of the topic and its ancestors: /a/b/ also shows /a/
            var shown = new HashSet<string>(StringComparer.Ordinal);
            foreach (var folder in topicFolders)
            {
                var path = NormalizeFolderPath(folder);
                while (shown.Add(path) && path != "/")
                    path = path[..(path.TrimEnd('/').LastIndexOf('/') + 1)];
            }
            return entries.Where(e => e.IsFile ? e.TopicId == topicId : shown.Contains(ChildFolderPath(e))).ToList();
        }

        /// <summary>
        /// Builds the breadcrumb from the channel root down to
        /// <paramref name="folder"/>, inclusive.
        /// </summary>
        public static List<(string Name, string Path)> Breadcrumbs(BsonFileManagerModel folder)
        {
            var crumbs = new List<(string, string)> { ("Files", "/") };
            var path = ChildFolderPath(folder);
            if (path == "/") return crumbs.Select(c => (c.Item1, c.Item2)).ToList();

            var acc = "/";
            foreach (var segment in path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                acc += segment + "/";
                crumbs.Add((segment, acc));
            }
            return crumbs;
        }

        /// <summary>
        /// Converts a stored entry into the <see cref="FsEntry"/> shape the
        /// <c>IFileService</c> mutation methods expect.
        /// </summary>
        public static FsEntry ToContent(BsonFileManagerModel m) => m.ToFsEntry();
    }
}

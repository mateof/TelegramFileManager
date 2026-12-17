using TelegramDownloader.Models;
using TelegramDownloader.Services.Library;

namespace TelegramDownloader.Services.Audiobooks
{
    /// <summary>The files of one book, found by <see cref="AudiobookGrouper"/>.</summary>
    public sealed class BookGroup
    {
        public required string GroupKey { get; init; }
        public required string FolderPath { get; init; }
        /// <summary>The name the book is read from: the book folder, or the file for single-file books.</summary>
        public required string Name { get; init; }
        /// <summary>The folder above, when it says something (an author, a series).</summary>
        public string? Context { get; init; }
        /// <summary>In playing order.</summary>
        public required List<BsonFileManagerModel> Files { get; init; }
    }

    /// <summary>
    /// Decides which audio files of a channel are audiobooks and groups them in
    /// books. Pure: no I/O.
    /// <list type="bullet">
    /// <item>Audio files under a folder rule <c>audiobook</c>, or under a folder named like
    /// one ("Audiolibros", "Audiobooks"...), are audiobooks. <c>.m4b</c> files are, anywhere
    /// (but not under an <c>ignore</c> rule).</item>
    /// <item>A folder below that root is one book: its files are the chapters, and disc
    /// folders ("CD1", "Parte 2") belong to the book above them.</item>
    /// <item>Files right in the root, and <c>.m4b</c> files, are books on their own; "Libro
    /// parte 1" and "Libro parte 2" are one.</item>
    /// </list>
    /// </summary>
    public static class AudiobookGrouper
    {
        public static List<BookGroup> Group(GeneralConfig config, long channelId, IEnumerable<BsonFileManagerModel> docs)
        {
            var byKey = new Dictionary<string, (string Folder, string Name, string? Context, List<BsonFileManagerModel> Files)>(StringComparer.OrdinalIgnoreCase);
            foreach (var doc in docs)
            {
                if (!doc.IsFile || string.IsNullOrEmpty(doc.Name) || !AudiobookNames.IsAudio(doc.Type ?? Path.GetExtension(doc.Name))) continue;
                var folder = LibraryFolderRules.Normalize(doc.FilterPath);
                var root = RootOf(config, channelId, folder, doc.Type ?? Path.GetExtension(doc.Name), doc.TopicId);
                if (root == null) continue;

                string key, bookFolder, name;
                string? context;
                var standalone = folder.Equals(root, StringComparison.OrdinalIgnoreCase) || AudiobookNames.IsBookOnly(doc.Type ?? Path.GetExtension(doc.Name));
                if (standalone)
                {
                    bookFolder = folder;
                    name = doc.Name;
                    context = AudiobookNames.FolderName(folder);
                    key = $"{channelId}:{folder}|{AudiobookNames.PartKey(doc.Name)}";
                }
                else
                {
                    bookFolder = folder;
                    // Disc folders belong to the book above them
                    while (AudiobookNames.IsDiscFolder(AudiobookNames.FolderName(bookFolder)) && !bookFolder.Equals(root, StringComparison.OrdinalIgnoreCase)
                           && LibraryFolderRules.IsWithin(AudiobookNames.Parent(bookFolder), root))
                        bookFolder = AudiobookNames.Parent(bookFolder);
                    name = AudiobookNames.FolderName(bookFolder) ?? doc.Name;
                    context = AudiobookNames.FolderName(AudiobookNames.Parent(bookFolder));
                    key = $"{channelId}:{bookFolder}";
                }

                if (!byKey.TryGetValue(key, out var group))
                    byKey[key] = group = (bookFolder, name, context, new List<BsonFileManagerModel>());
                group.Files.Add(doc);
            }

            return byKey.Select(kv => new BookGroup
            {
                GroupKey = kv.Key,
                FolderPath = kv.Value.Folder,
                Name = kv.Value.Name,
                Context = AudiobookNames.IsBookFolderName(kv.Value.Context) ? null : kv.Value.Context,
                Files = Order(kv.Value.Files)
            }).ToList();
        }

        /// <summary>Playing order: folder (disc) first, then the file name, numbers as numbers.</summary>
        public static List<BsonFileManagerModel> Order(IEnumerable<BsonFileManagerModel> files) =>
            files.OrderBy(f => LibraryFolderRules.Normalize(f.FilterPath), Comparer<string>.Create(AudiobookNames.NaturalCompare))
                .ThenBy(f => f.Name, Comparer<string>.Create(AudiobookNames.NaturalCompare))
                .ToList();

        /// <summary>
        /// The audiobook root a file is under: the folder of its <c>audiobook</c> rule, else the
        /// deepest audiobook-named folder; for <c>.m4b</c> files, their own folder. Null: not an audiobook.
        /// </summary>
        public static string? RootOf(GeneralConfig config, long channelId, string folder, string? extension, int? topicId = null)
        {
            var rule = LibraryFolderRules.ResolveRule(config, channelId, folder, topicId);
            if (rule?.Kind == LibraryRuleKind.Ignore) return null;
            // A topic of audiobooks: its files are books on their own (or the parts of one), wherever they are
            if (rule?.Kind == LibraryRuleKind.Audiobook) return rule.TopicId != null ? folder : LibraryFolderRules.Normalize(rule.Path);
            var named = AudiobookNames.BookRootFromPath(folder);
            if (named != null) return named;
            return AudiobookNames.IsBookOnly(extension) ? folder : null;
        }
    }
}

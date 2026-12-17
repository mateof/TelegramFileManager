using TelegramDownloader.Models;
using TelegramDownloader.Models.Library;

namespace TelegramDownloader.Services.Library
{
    public static class LibraryRuleKind
    {
        public const string Movie = LibraryKind.Movie;
        public const string Series = LibraryKind.Series;
        public const string Ignore = "ignore";
        /// <summary>Audiobooks: the movie and series scan leaves the folder alone, the audiobook scan reads it.</summary>
        public const string Audiobook = "audiobook";
        /// <summary>Documentaries: each file is a movie or an episode, as its name says, and the title goes to the documentaries.</summary>
        public const string Documentary = LibraryKind.Documentary;

        public static bool IsValid(string? kind) => kind == Movie || kind == Series || kind == Ignore || kind == Audiobook || kind == Documentary;

        /// <summary>Kinds whose files the movie and series scan does not identify.</summary>
        public static bool IsNotVideoLibrary(string? kind) => kind == Ignore || kind == Audiobook;
    }

    /// <summary>
    /// Decides what a folder of a channel holds: an explicit rule from the
    /// configuration (longest matching path wins), else a hint taken from the
    /// folder names on the path ("Series", "Películas"...), else nothing.
    /// </summary>
    public static class LibraryFolderRules
    {
        private static readonly HashSet<string> SeriesNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "series", "serie", "tv", "tv shows", "tvshows", "shows", "temporadas"
        };

        private static readonly HashSet<string> MovieNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "peliculas", "pelicula", "pelis", "cine", "movies", "movie", "films", "film"
        };

        private static readonly HashSet<string> DocumentaryNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "documentales", "documental", "documentaries", "documentary", "documentaires", "documentaire", "documentarios", "documentario", "docus"
        };

        /// <summary>Canonical folder path: forward slashes, leading and trailing slash.</summary>
        public static string Normalize(string? path)
        {
            var p = (path ?? string.Empty).Replace('\\', '/').Trim();
            if (!p.StartsWith('/')) p = "/" + p;
            if (!p.EndsWith('/')) p += "/";
            while (p.Contains("//")) p = p.Replace("//", "/");
            return p;
        }

        /// <summary>Whether a folder is <paramref name="root"/> or is below it.</summary>
        public static bool IsWithin(string? folderPath, string? root) =>
            Normalize(folderPath).StartsWith(Normalize(root), StringComparison.OrdinalIgnoreCase);

        /// <summary>The folders with normalized paths, without repeated ones nor those inside another one.</summary>
        public static List<LibraryScanFolder> Outermost(IEnumerable<LibraryScanFolder> folders)
        {
            var result = new List<LibraryScanFolder>();
            foreach (var folder in folders.Select(f => new LibraryScanFolder { ChannelId = f.ChannelId, Path = Normalize(f.Path) }).OrderBy(f => f.Path.Length))
            {
                if (!result.Any(r => r.ChannelId == folder.ChannelId && IsWithin(folder.Path, r.Path)))
                    result.Add(folder);
            }
            return result;
        }

        /// <summary>The kind the explicit rule of a folder (or topic) sets, or null.</summary>
        public static string? Resolve(GeneralConfig config, long channelId, string? folderPath, int? topicId = null) =>
            ResolveRule(config, channelId, folderPath, topicId)?.Kind;

        /// <summary>
        /// The explicit rule for a file: the rule of its topic (in a group with
        /// topics), else the rule of its folder, or null.
        /// </summary>
        public static LibraryFolderRule? ResolveRule(GeneralConfig config, long channelId, string? folderPath, int? topicId = null)
        {
            var rules = config.LibraryFolderRules;
            if (rules == null || rules.Count == 0) return null;
            if (topicId is int topic)
            {
                var ofTopic = rules.FirstOrDefault(r => r.ChannelId == channelId && r.TopicId == topic && LibraryRuleKind.IsValid(r.Kind));
                if (ofTopic != null) return ofTopic;
            }
            var folder = Normalize(folderPath);
            LibraryFolderRule? best = null;
            foreach (var rule in rules)
            {
                if (rule.ChannelId != channelId || rule.TopicId != null || !LibraryRuleKind.IsValid(rule.Kind)) continue;
                var rulePath = Normalize(rule.Path);
                if (!folder.StartsWith(rulePath, StringComparison.OrdinalIgnoreCase)) continue;
                if (best == null || rulePath.Length > Normalize(best.Path).Length)
                    best = rule;
            }
            return best;
        }

        /// <summary>A kind suggested by the folder names themselves ("Series/", "Películas/", "Audiolibros/"). Deepest wins.</summary>
        public static string? HintFromPath(string? folderPath)
        {
            var segments = Normalize(folderPath).Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int i = segments.Length - 1; i >= 0; i--)
            {
                var name = MediaNameParser.NormalizeForMatch(segments[i]);
                if (Audiobooks.AudiobookNames.IsBookFolderName(segments[i])) return LibraryRuleKind.Audiobook;
                if (DocumentaryNames.Contains(name)) return LibraryRuleKind.Documentary;
                if (SeriesNames.Contains(name)) return LibraryRuleKind.Series;
                if (MovieNames.Contains(name)) return LibraryRuleKind.Movie;
            }
            return null;
        }

        /// <summary>Rule first, folder-name hint second.</summary>
        public static string? Effective(GeneralConfig config, long channelId, string? folderPath) =>
            Resolve(config, channelId, folderPath) ?? HintFromPath(folderPath);

        /// <summary>The rules with the one of that exact folder (or topic) replaced, or removed when there is no new one.</summary>
        public static List<LibraryFolderRule> With(IEnumerable<LibraryFolderRule>? rules, long channelId, string path, LibraryFolderRule? rule, int? topicId = null)
        {
            var normalized = Normalize(path);
            var result = (rules ?? Enumerable.Empty<LibraryFolderRule>())
                .Where(r => !Same(r, channelId, normalized, topicId)).ToList();
            if (rule != null) result.Add(rule);
            return result;
        }

        /// <summary>The rule set for exactly that folder (or, with <paramref name="topicId"/>, that topic).</summary>
        public static LibraryFolderRule? Find(IEnumerable<LibraryFolderRule>? rules, long channelId, string path, int? topicId = null)
        {
            var normalized = Normalize(path);
            return rules?.FirstOrDefault(r => Same(r, channelId, normalized, topicId));
        }

        private static bool Same(LibraryFolderRule r, long channelId, string normalizedPath, int? topicId) =>
            r.ChannelId == channelId && r.TopicId == topicId
            && (topicId != null || Normalize(r.Path).Equals(normalizedPath, StringComparison.OrdinalIgnoreCase));
    }
}

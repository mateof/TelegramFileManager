using MongoDB.Bson.Serialization.Attributes;

namespace TelegramDownloader.Models.Library
{
    /// <summary>Kinds of list of a user.</summary>
    public static class LibraryListKind
    {
        /// <summary>Titles added by hand, in the order the user wants.</summary>
        public const string Manual = "manual";
        /// <summary>A saved filter: its titles are the ones that pass it, always up to date.</summary>
        public const string Smart = "smart";

        public static bool IsValid(string? kind) => kind is Manual or Smart;
    }

    /// <summary>
    /// A list of movies and series of one user (its profile): "Mi lista" (to
    /// watch later, made by itself), lists of its own, and smart lists.
    /// </summary>
    [BsonIgnoreExtraElements]
    public class LibraryList
    {
        [BsonId]
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>The user it belongs to (<c>default</c> is the administrator).</summary>
        public string Profile { get; set; } = "default";

        public string Name { get; set; } = string.Empty;
        public string Kind { get; set; } = LibraryListKind.Manual;

        /// <summary>The "watch later" list of the user: it cannot be deleted nor renamed.</summary>
        public bool IsWatchlist { get; set; }

        /// <summary>Movies watched to the end leave the list by themselves (series stay until finished).</summary>
        public bool RemoveWatched { get; set; }

        /// <summary>Manual lists: their titles, in order.</summary>
        public List<LibraryListEntry> Items { get; set; } = new();

        /// <summary>Smart lists: what a title must be.</summary>
        public LibraryListFilter? Filter { get; set; }

        /// <summary>Place among the lists of the user.</summary>
        public int Order { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>Id of the watchlist of a profile (one per user, made the first time it is asked for).</summary>
        public static string WatchlistId(string profile) => $"{profile}:watchlist";
    }

    public class LibraryListEntry
    {
        public string ItemId { get; set; } = string.Empty;
        public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>The filter of a smart list: the same as the catalogue's, plus its order.</summary>
    public class LibraryListFilter
    {
        /// <summary><c>movie</c>, <c>series</c> or null for both.</summary>
        public string? Kind { get; set; }
        public string? Genre { get; set; }
        public string? Search { get; set; }
        public int? MinYear { get; set; }
        public int? MaxYear { get; set; }
        public double? MinRating { get; set; }
        public int? MaxRuntime { get; set; }
        /// <summary><c>unwatched</c>, <c>inprogress</c>, <c>watched</c> or null.</summary>
        public string? Watch { get; set; }
        /// <summary>Only titles with more than one file for the same movie or episode.</summary>
        public bool Duplicates { get; set; }
        /// <summary><c>title</c>, <c>year</c>, <c>added</c>, <c>rating</c> or <c>lastplayed</c>.</summary>
        public string? SortBy { get; set; }
        public bool SortDescending { get; set; }
        /// <summary>At most this many titles (null: all).</summary>
        public int? Limit { get; set; }
    }
}

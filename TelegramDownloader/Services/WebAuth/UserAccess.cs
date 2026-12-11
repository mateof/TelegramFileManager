using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;

namespace TelegramDownloader.Services.WebAuth
{
    /// <summary>The parts of the app the administrator can open to a user.</summary>
    public static class UserSections
    {
        /// <summary>Movies and series: the catalogue (within the age limit), its own progress, and playing their files.</summary>
        public const string Library = "library";

        public static readonly string[] All = { Library };

        public static bool IsValid(string? section) => section != null && All.Contains(section);
    }

    /// <summary>
    /// What a user who is not the administrator may reach. Default deny: only
    /// what is listed here, for the sections and channels it was given.
    /// </summary>
    public interface IUserAccess
    {
        Task<bool> AllowsAsync(CurrentUser user, WebPathKind kind, string path, string method);
    }

    public sealed class UserAccess : IUserAccess
    {
        private readonly ILibraryDbService _library;

        public UserAccess(ILibraryDbService library) => _library = library;

        /// <summary>Read-only views of a channel the user was given.</summary>
        private static readonly string[][] ChannelReads =
        {
            new string[0],
            new[] { "messages" },
            new[] { "messages", "window" },
            new[] { "messages", "search" },
            new[] { "messages", "counts" },
            new[] { "image" },
            new[] { "files" },
            new[] { "files", "search" },
            new[] { "files", "*" },
            new[] { "files", "*", "content" },
            new[] { "files", "*", "transcoded" },
            new[] { "files", "*", "stream" },
            new[] { "messages", "#", "content" },
            new[] { "messages", "#", "thumbnail" }
        };

        /// <summary>Of a channel it was not given, only the files of the library titles it may see.</summary>
        private static readonly string[][] LibraryMedia =
        {
            new[] { "files", "*" },
            new[] { "files", "*", "content" },
            new[] { "files", "*", "transcoded" },
            new[] { "files", "*", "stream" }
        };

        /// <summary>Library endpoints that only read (and that filter by the user).</summary>
        private static readonly string[][] LibraryReads =
        {
            new[] { "items" },
            new[] { "items", "*" },
            new[] { "random" },
            new[] { "up-next" },
            new[] { "people", "*" },
            new[] { "collections" },
            new[] { "collections", "*" },
            new[] { "continue" },
            new[] { "recent" },
            new[] { "genres" },
            new[] { "stats" },
            new[] { "lists" },
            new[] { "lists", "*" },
            new[] { "images", "*" },
            new[] { "watch", "history" },
            new[] { "watch", "#", "*" },
            new[] { "files", "#", "*" }
        };

        /// <summary>Library endpoints that save the user's own progress.</summary>
        private static readonly (string Method, string[] Path)[] LibraryWrites =
        {
            ("PUT", new[] { "watch", "#", "*" }),
            ("DELETE", new[] { "watch", "#", "*" }),
            ("POST", new[] { "watch", "#", "*", "watched" }),
            ("DELETE", new[] { "watch", "#", "*", "watched" }),
            ("POST", new[] { "items", "*", "watched" }),
            // Its own lists
            ("POST", new[] { "lists" }),
            ("PUT", new[] { "lists", "order" }),
            ("PATCH", new[] { "lists", "*" }),
            ("DELETE", new[] { "lists", "*" }),
            ("PUT", new[] { "lists", "*", "items", "*" }),
            ("DELETE", new[] { "lists", "*", "items", "*" }),
            ("PUT", new[] { "lists", "*", "order" }),
            ("DELETE", new[] { "items", "*", "watched" })
        };

        public async Task<bool> AllowsAsync(CurrentUser user, WebPathKind kind, string path, string method)
        {
            if (user.IsAdmin) return true;
            if (kind is WebPathKind.WebAuth or WebPathKind.Ping or WebPathKind.Public) return true;
            if (ReferenceEquals(user, CurrentUser.Nobody)) return false;

            var read = HttpMethods.IsGet(method) || HttpMethods.IsHead(method);
            var segments = path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            var p = new PathString(path);

            // What any signed-in user may ask: the features of the server.
            if (read && p.Equals("/api/mobile/capabilities", StringComparison.OrdinalIgnoreCase)) return true;

            if (p.StartsWithSegments("/api/v1/channels", StringComparison.OrdinalIgnoreCase))
                return read && await ChannelAsync(user, segments[3..]);

            if (p.StartsWithSegments("/api/v1/library", StringComparison.OrdinalIgnoreCase))
            {
                if (!user.Permissions.Sections.Contains(UserSections.Library)) return false;
                var rest = segments[3..];
                if (read) return LibraryReads.Any(r => Matches(r, rest));
                return LibraryWrites.Any(w => string.Equals(w.Method, method, StringComparison.OrdinalIgnoreCase) && Matches(w.Path, rest));
            }

            return false;
        }

        /// <summary><c>/api/v1/channels/...</c>: the list (filtered by the controller), its channels, and library files.</summary>
        private async Task<bool> ChannelAsync(CurrentUser user, string[] rest)
        {
            if (rest.Length == 0) return user.Permissions.Channels.Count > 0;
            if (!long.TryParse(rest[0], out var channelId)) return false;
            var inside = rest[1..];

            if (user.Permissions.Channels.Contains(channelId) && ChannelReads.Any(r => Matches(r, inside)))
                return true;

            // A title of the library may live in a channel the user was not given.
            if (user.Permissions.Sections.Contains(UserSections.Library) && LibraryMedia.Any(r => Matches(r, inside)))
                return await LibraryFileVisibleAsync(user, channelId, inside[1]);

            return false;
        }

        private async Task<bool> LibraryFileVisibleAsync(CurrentUser user, long channelId, string fileId)
        {
            var file = await _library.GetFile(channelId, fileId);
            if (file?.ItemId == null || file.Status == LibraryFileStatus.Ignored) return false;
            var item = await _library.GetItem(file.ItemId);
            if (item == null) return false;
            if (GeneralConfigStatic.config?.HiddenChannels?.Contains(channelId) == true) return false;
            return LibraryAgeRating.Allows(user.Permissions.MaxAge, item);
        }

        /// <summary><c>*</c> is any segment, <c>#</c> a number.</summary>
        private static bool Matches(string[] pattern, string[] segments)
        {
            if (pattern.Length != segments.Length) return false;
            for (int i = 0; i < pattern.Length; i++)
            {
                var want = pattern[i];
                if (want == "*") continue;
                if (want == "#") { if (!long.TryParse(segments[i], out _)) return false; continue; }
                if (!string.Equals(want, segments[i], StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
    }
}

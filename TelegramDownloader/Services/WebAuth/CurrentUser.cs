using TelegramDownloader.Models;

namespace TelegramDownloader.Services.WebAuth
{
    /// <summary>
    /// Who made a request. The administrator is whoever gets in with the web
    /// password, a passkey, the server API key, the LAN bypass or, without a
    /// password, anyone. Any other user signed in with its own name and
    /// password, or with the key of an app signed in as it.
    /// </summary>
    public sealed record CurrentUser(string Id, string Name, bool IsAdmin, WebUserPermissions Permissions)
    {
        public static CurrentUser Admin { get; } = new(WebUser.AdminId, WebUser.AdminName, true, new WebUserPermissions());

        /// <summary>A user that no longer exists: it may reach nothing.</summary>
        public static CurrentUser Nobody { get; } = new("-", "-", false, new WebUserPermissions());

        public static CurrentUser From(WebUser user) =>
            user.IsAdmin ? Admin : new CurrentUser(user.Id, user.Name, false, user.Permissions.Clone());

        /// <summary>The profile its progress in the library is kept under.</summary>
        public string Profile => Id;
    }

    public static class CurrentUserHttpContextExtensions
    {
        public const string ItemKey = "tfm.user";

        /// <summary>
        /// The user of the request, set by the access middleware. Without it
        /// (a request the middleware did not see) the administrator, as before
        /// there were users.
        /// </summary>
        public static CurrentUser GetCurrentUser(this HttpContext? context) =>
            context != null && context.Items.TryGetValue(ItemKey, out var u) && u is CurrentUser user ? user : CurrentUser.Admin;
    }

    /// <summary>
    /// What a user who is not the administrator may reach. By default nothing:
    /// only its own session (sign in and out, its password and its devices).
    /// </summary>
    public static class UserAccess
    {
        public static bool Allows(CurrentUser user, WebPathKind kind, string path, string method)
        {
            if (user.IsAdmin) return true;
            return kind is WebPathKind.WebAuth or WebPathKind.Ping or WebPathKind.Public;
        }
    }
}

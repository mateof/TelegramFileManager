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
            user.IsAdmin ? Admin : new CurrentUser(user.Id, user.Name, false, user.Permissions.Clone()) { IsProfile = user.IsProfile };

        /// <summary>A profile of the administrator, not a user with a password.</summary>
        public bool IsProfile { get; init; }

        /// <summary>The profile its progress in the library is kept under.</summary>
        public string Profile => Id;

        /// <summary>Whether it may browse some channel.</summary>
        public bool HasChannels => IsAdmin || Permissions.AllChannels || Permissions.Channels.Count > 0;

        /// <summary>
        /// May browse and play the files of the channel: one it was given, or
        /// with "all channels" any that is not hidden.
        /// </summary>
        public bool MayBrowseChannel(long channelId) =>
            IsAdmin
            || Permissions.Channels.Contains(channelId)
            || (Permissions.AllChannels && GeneralConfigStatic.config?.HiddenChannels?.Contains(channelId) != true);

        /// <summary>May download files (attachments) and keep them offline.</summary>
        public bool CanDownload => IsAdmin || Permissions.CanDownload;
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
}

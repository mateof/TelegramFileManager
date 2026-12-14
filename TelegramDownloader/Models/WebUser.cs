using MongoDB.Bson.Serialization.Attributes;

namespace TelegramDownloader.Models
{
    /// <summary>
    /// A person who signs in to the server. The owner (the web password of
    /// <see cref="WebAuthSettings"/>) is the administrator and has the id
    /// <see cref="AdminId"/>; a record with that id only keeps the devices of
    /// the administrator. Every other user has a name and a password of its
    /// own, and its own progress in the library (it is also its profile).
    /// </summary>
    [BsonIgnoreExtraElements]
    public class WebUser
    {
        /// <summary>Id of the administrator, also the profile of everything saved before there were users.</summary>
        public const string AdminId = "default";

        /// <summary>Name the administrator signs in with (the password is the web password).</summary>
        public const string AdminName = "admin";

        [BsonId]
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        public string Name { get; set; } = string.Empty;

        /// <summary>PBKDF2 hash (see <c>WebPasswordHasher</c>). Null for the administrator record.</summary>
        public string? PasswordHash { get; set; }

        /// <summary>Changes with the password: the sessions of the user stop working.</summary>
        public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>A disabled user cannot sign in, and its sessions and devices stop working.</summary>
        public bool Disabled { get; set; }

        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
        public DateTime? LastLoginUtc { get; set; }

        /// <summary>Apps signed in as this user (each one with its own key).</summary>
        public List<WebUserDevice> Devices { get; set; } = new();

        /// <summary>What the user may see. Empty: nothing.</summary>
        public WebUserPermissions Permissions { get; set; } = new();

        /// <summary>
        /// A profile of the administrator (a child, for example): it has no
        /// password and nobody signs in with it; a browser or an app signed in
        /// as the administrator switches to it. Its permissions, progress and
        /// lists work as those of any user.
        /// </summary>
        public bool IsProfile { get; set; }

        /// <summary>PBKDF2 hash of the PIN asked when switching to this profile (also the administrator's). Null: no PIN.</summary>
        public string? PinHash { get; set; }

        [BsonIgnore]
        public bool HasPin => !string.IsNullOrEmpty(PinHash);

        [BsonIgnore]
        public bool IsAdmin => Id == AdminId;

        public WebUser Clone()
        {
            var copy = (WebUser)MemberwiseClone();
            copy.Devices = Devices.Select(d => d.Clone()).ToList();
            copy.Permissions = Permissions.Clone();
            return copy;
        }
    }

    /// <summary>An app signed in as a user. Only a hash of its key is kept.</summary>
    public class WebUserDevice
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = string.Empty;

        /// <summary>SHA-256 of the key, hex.</summary>
        public string TokenHash { get; set; } = string.Empty;

        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
        public DateTime? LastUsedUtc { get; set; }

        /// <summary>
        /// For an app of the administrator: the profile it is using. Null: the
        /// administrator; <see cref="ChooseProfile"/>: its profile was deleted
        /// and it reaches nothing until it chooses another.
        /// </summary>
        public string? ProfileId { get; set; }

        public const string ChooseProfile = "-";

        public WebUserDevice Clone() => (WebUserDevice)MemberwiseClone();
    }

    /// <summary>What a user who is not the administrator may see.</summary>
    public class WebUserPermissions
    {
        /// <summary>Parts of the app it may open (see <c>UserSections</c>).</summary>
        public List<string> Sections { get; set; } = new();

        /// <summary>Channels whose files it may browse and play.</summary>
        public List<long> Channels { get; set; } = new();

        /// <summary>
        /// Every channel, also those added later, except the hidden ones (a
        /// hidden channel is only open when it is in <see cref="Channels"/>).
        /// </summary>
        public bool AllChannels { get; set; }

        /// <summary>Highest age rating of the library it may see; null: no limit.</summary>
        public int? MaxAge { get; set; }

        /// <summary>May save files (attachments) and keep them in its apps to watch offline.</summary>
        public bool CanDownload { get; set; }

        public WebUserPermissions Clone() => new()
        {
            Sections = Sections.ToList(),
            Channels = Channels.ToList(),
            AllChannels = AllChannels,
            MaxAge = MaxAge,
            CanDownload = CanDownload
        };
    }
}

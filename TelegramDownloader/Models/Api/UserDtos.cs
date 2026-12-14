namespace TelegramDownloader.Models.Api
{
    /// <summary>What a user may see (see <see cref="WebUserPermissions"/>).</summary>
    public class ApiUserPermissionsDto
    {
        /// <summary>Parts of the app it may open. Empty: none.</summary>
        public List<string> Sections { get; set; } = new();
        /// <summary>Channels whose files it may browse and play. Empty: none.</summary>
        public List<long> Channels { get; set; } = new();
        /// <summary>Every channel, also future ones, except the hidden ones (those only when listed in <c>channels</c>).</summary>
        public bool AllChannels { get; set; }
        /// <summary>Highest age rating of the library it may see; null: no limit.</summary>
        public int? MaxAge { get; set; }
        /// <summary>May download files, also to watch them offline in its apps.</summary>
        public bool CanDownload { get; set; }

        public static ApiUserPermissionsDto From(WebUserPermissions p) => new()
        {
            Sections = p.Sections.ToList(),
            Channels = p.Channels.ToList(),
            AllChannels = p.AllChannels,
            MaxAge = p.MaxAge,
            CanDownload = p.CanDownload
        };
    }

    /// <summary>The user of the request, in the web-auth status.</summary>
    public class WebAuthUserDto
    {
        /// <summary><c>default</c> for the administrator.</summary>
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool IsAdmin { get; set; }
        /// <summary>A profile of the administrator (no password of its own).</summary>
        public bool IsProfile { get; set; }
        /// <summary>May download files and keep them offline (always for the administrator).</summary>
        public bool CanDownload { get; set; }
        /// <summary>Null for the administrator, who sees everything.</summary>
        public ApiUserPermissionsDto? Permissions { get; set; }
    }

    /// <summary>An app signed in as a user.</summary>
    public class ApiUserDeviceDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public DateTime CreatedUtc { get; set; }
        public DateTime? LastUsedUtc { get; set; }
        /// <summary>The request was made with the key of this device.</summary>
        public bool Current { get; set; }

        public static ApiUserDeviceDto From(WebUserDevice d, string? currentId = null) => new()
        {
            Id = d.Id,
            Name = d.Name,
            CreatedUtc = d.CreatedUtc,
            LastUsedUtc = d.LastUsedUtc,
            Current = d.Id == currentId
        };
    }

    /// <summary>A user, as the administrator sees it.</summary>
    public class ApiUserDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool Disabled { get; set; }
        /// <summary>A profile of the administrator: no password, chosen in "Who is watching?".</summary>
        public bool IsProfile { get; set; }
        /// <summary>Switching to the profile asks for a PIN.</summary>
        public bool HasPin { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime? LastLoginUtc { get; set; }
        public List<ApiUserDeviceDto> Devices { get; set; } = new();
        public ApiUserPermissionsDto Permissions { get; set; } = new();

        public static ApiUserDto From(WebUser u) => new()
        {
            Id = u.Id,
            Name = u.Name,
            Disabled = u.Disabled,
            IsProfile = u.IsProfile,
            HasPin = u.HasPin,
            CreatedUtc = u.CreatedUtc,
            LastLoginUtc = u.LastLoginUtc,
            Devices = u.Devices.OrderByDescending(d => d.LastUsedUtc ?? d.CreatedUtc).Select(d => ApiUserDeviceDto.From(d)).ToList(),
            Permissions = ApiUserPermissionsDto.From(u.Permissions)
        };
    }

    /// <summary>Body of <c>POST /api/v1/users</c>.</summary>
    public class UserCreateRequest
    {
        public string? Name { get; set; }
        /// <summary>At least 8 characters.</summary>
        public string? Password { get; set; }
    }

    /// <summary>Body of <c>POST /api/v1/users/profiles</c>.</summary>
    public class UserProfileCreateRequest
    {
        public string? Name { get; set; }
        /// <summary>Optional: 4 to 8 digits.</summary>
        public string? Pin { get; set; }
    }

    /// <summary>Whether a profile (or the administrator) has a PIN.</summary>
    public class UserPinStatusDto
    {
        public bool HasPin { get; set; }
    }

    /// <summary>Body of <c>PUT /api/v1/users/{id}/pin</c>: 4 to 8 digits, or null/empty to remove it.</summary>
    public class UserPinRequest
    {
        public string? Pin { get; set; }
    }

    /// <summary>Body of <c>PATCH /api/v1/users/{id}</c>: only the fields sent change.</summary>
    public class UserUpdateRequest
    {
        public string? Name { get; set; }
        /// <summary>A disabled user cannot sign in, and its sessions and apps stop working.</summary>
        public bool? Disabled { get; set; }
    }

    /// <summary>Body of <c>PUT /api/v1/users/{id}/password</c>. Signs the user out everywhere but its apps.</summary>
    public class UserPasswordRequest
    {
        public string? Password { get; set; }
    }

    /// <summary>Body of <c>POST /api/v1/web-auth/devices</c>.</summary>
    public class WebAuthDeviceLoginRequest
    {
        /// <summary>Empty or <c>admin</c>: the administrator, with the web password.</summary>
        public string? Username { get; set; }
        public string? Password { get; set; }
        /// <summary>Shown in the list of devices, e.g. "Fire TV del salón".</summary>
        public string? DeviceName { get; set; }
    }

    /// <summary>Answer of <c>POST /api/v1/web-auth/devices</c>: the key is shown only this once.</summary>
    public class WebAuthDeviceTokenDto
    {
        /// <summary>Send it as <c>X-Api-Key</c> (or <c>apiKey</c> in media URLs), like the server API key.</summary>
        public string Token { get; set; } = string.Empty;
        public ApiUserDeviceDto Device { get; set; } = new();
        public WebAuthUserDto User { get; set; } = new();
    }
}

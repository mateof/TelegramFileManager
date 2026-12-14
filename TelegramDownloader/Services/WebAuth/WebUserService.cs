using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;

namespace TelegramDownloader.Services.WebAuth
{
    /// <summary>
    /// The users of the server (see <see cref="WebUser"/>): kept in memory,
    /// saved in MongoDB, and the keys of the apps signed in as each of them.
    /// </summary>
    public interface IWebUserService
    {
        /// <summary>The users that are not the administrator, by name.</summary>
        IReadOnlyList<WebUser> Users { get; }

        /// <summary>A copy of the user, or null. <see cref="WebUser.AdminId"/> gives the administrator record (devices only).</summary>
        WebUser? Get(string id);

        /// <summary>Raised after any change.</summary>
        event Action? Changed;

        Task LoadAsync(bool databaseAvailable);

        /// <summary>The user with that name and password, null when they do not match or it is disabled.</summary>
        WebUser? VerifyLogin(string? name, string? password);

        Task<(WebUser? User, string? Error)> CreateAsync(string? name, string? password);
        /// <summary>Renames or (dis)ables a user. Null when done, else the error.</summary>
        Task<string?> UpdateAsync(string id, string? name, bool? disabled);
        Task<string?> SetPasswordAsync(string id, string? password);
        Task<string?> SetPermissionsAsync(string id, WebUserPermissions permissions);
        Task<bool> DeleteAsync(string id);

        /// <summary>Signs an app in as the user: the key is returned once, only its hash is kept.</summary>
        Task<(WebUserDevice Device, string Token)> AddDeviceAsync(string userId, string? deviceName);
        Task<bool> RemoveDeviceAsync(string userId, string deviceId);

        /// <summary>The user (and device) of an app key; null when unknown or the user is disabled.</summary>
        (WebUser User, WebUserDevice Device)? FindByToken(string? token);

        /// <summary>The profiles of the administrator, by name.</summary>
        IReadOnlyList<WebUser> Profiles { get; }

        /// <summary>Creates a profile of the administrator, with an optional PIN. It sees nothing until it is given permissions.</summary>
        Task<(WebUser? User, string? Error)> CreateProfileAsync(string? name, string? pin);

        /// <summary>Sets or (with null or empty) removes the PIN of a profile or of the administrator.</summary>
        Task<string?> SetPinAsync(string id, string? pin);

        /// <summary>Whether the PIN opens the profile (or the administrator); always true without a PIN.</summary>
        bool VerifyPin(string id, string? pin);

        /// <summary>The profile an app of the administrator uses (null: the administrator).</summary>
        Task<string?> SetDeviceProfileAsync(string deviceId, string? profileId);
    }

    public sealed class WebUserService : IWebUserService
    {
        public const int MinNameLength = 2;
        public const int MaxNameLength = 32;
        public const int MaxDevices = 50;
        public const string TokenPrefix = "tfmu_";
        public const int MinPinLength = 4;
        public const int MaxPinLength = 8;

        /// <summary>How often the last use of a device is written.</summary>
        private static readonly TimeSpan TouchInterval = TimeSpan.FromHours(1);

        private readonly IDbService _db;
        private readonly ILogger<WebUserService> _logger;
        private readonly SemaphoreSlim _lock = new(1, 1);
        private volatile IReadOnlyDictionary<string, WebUser> _users = new Dictionary<string, WebUser>();
        private volatile IReadOnlyDictionary<string, (string UserId, string DeviceId)> _tokens = new Dictionary<string, (string, string)>();
        private readonly ConcurrentDictionary<string, DateTime> _touched = new();
        private bool _databaseAvailable;

        public WebUserService(IDbService db, ILogger<WebUserService> logger)
        {
            _db = db;
            _logger = logger;
        }

        public event Action? Changed;

        public IReadOnlyList<WebUser> Profiles =>
            _users.Values.Where(u => u.IsProfile).OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).Select(u => u.Clone()).ToList();

        public IReadOnlyList<WebUser> Users =>
            _users.Values.Where(u => !u.IsAdmin).OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).Select(u => u.Clone()).ToList();

        public WebUser? Get(string id) => _users.TryGetValue(id, out var u) ? u.Clone() : null;

        public async Task LoadAsync(bool databaseAvailable)
        {
            _databaseAvailable = databaseAvailable;
            if (!databaseAvailable) return;
            try
            {
                var users = await _db.LoadWebUsers();
                Publish(users.ToDictionary(u => u.Id));
                _logger.LogInformation("Users: {Count}", users.Count(u => !u.IsAdmin));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not load the users from MongoDB");
            }
        }

        public WebUser? VerifyLogin(string? name, string? password)
        {
            var user = FindByName(name);
            if (user == null || user.Disabled || user.IsAdmin || user.IsProfile) return null;
            if (!WebPasswordHasher.Verify(user.PasswordHash, password, out var needsRehash)) return null;
            var id = user.Id;
            _ = Task.Run(() => MutateAsync(id, u =>
            {
                u.LastLoginUtc = DateTime.UtcNow;
                if (needsRehash && password != null) u.PasswordHash = WebPasswordHasher.Hash(password);
                return null;
            }, notify: false));
            return user.Clone();
        }

        public async Task<(WebUser? User, string? Error)> CreateAsync(string? name, string? password)
        {
            var error = ValidateName(name) ?? WebPasswordHasher.Validate(password);
            if (error != null) return (null, error);
            var user = new WebUser { Name = name!.Trim(), PasswordHash = WebPasswordHasher.Hash(password!) };
            await _lock.WaitAsync();
            try
            {
                if (FindByName(user.Name) != null) return (null, "A user with that name already exists.");
                await Save(user);
                var next = _users.ToDictionary(kv => kv.Key, kv => kv.Value);
                next[user.Id] = user;
                Publish(next);
            }
            finally
            {
                _lock.Release();
            }
            _logger.LogInformation("User {Name} created", user.Name);
            RaiseChanged();
            return (user.Clone(), null);
        }

        public Task<string?> UpdateAsync(string id, string? name, bool? disabled)
        {
            if (name != null)
            {
                var error = ValidateName(name);
                if (error != null) return Task.FromResult<string?>(error);
                var other = FindByName(name);
                if (other != null && other.Id != id) return Task.FromResult<string?>("A user with that name already exists.");
            }
            return MutateAsync(id, u =>
            {
                if (u.IsAdmin) return "The administrator cannot be changed here.";
                if (name != null) u.Name = name.Trim();
                if (disabled.HasValue && disabled.Value != u.Disabled)
                {
                    u.Disabled = disabled.Value;
                    u.SecurityStamp = NewStamp();
                }
                return null;
            });
        }

        public Task<string?> SetPasswordAsync(string id, string? password)
        {
            var error = WebPasswordHasher.Validate(password);
            if (error != null) return Task.FromResult<string?>(error);
            return MutateAsync(id, u =>
            {
                if (u.IsAdmin) return "The administrator password is the web password.";
                if (u.IsProfile) return "A profile has no password: give it a PIN.";
                u.PasswordHash = WebPasswordHasher.Hash(password!);
                u.SecurityStamp = NewStamp();
                return null;
            });
        }

        public Task<string?> SetPermissionsAsync(string id, WebUserPermissions permissions) =>
            MutateAsync(id, u =>
            {
                if (u.IsAdmin) return "The administrator sees everything.";
                u.Permissions = permissions.Clone();
                return null;
            });

        public async Task<bool> DeleteAsync(string id)
        {
            if (id == WebUser.AdminId) return false;
            await _lock.WaitAsync();
            try
            {
                if (!_users.ContainsKey(id)) return false;
                if (_databaseAvailable) await _db.DeleteWebUser(id);
                var next = _users.Where(kv => kv.Key != id).ToDictionary(kv => kv.Key, kv => kv.Value);
                // The apps that were using a deleted profile reach nothing until they
                // choose another: never the administrator.
                if (next.TryGetValue(WebUser.AdminId, out var admin) && admin.Devices.Any(d => d.ProfileId == id))
                {
                    var changed = admin.Clone();
                    foreach (var d in changed.Devices.Where(d => d.ProfileId == id)) d.ProfileId = WebUserDevice.ChooseProfile;
                    await Save(changed);
                    next[WebUser.AdminId] = changed;
                }
                Publish(next);
            }
            finally
            {
                _lock.Release();
            }
            _logger.LogInformation("User {Id} deleted", id);
            RaiseChanged();
            return true;
        }

        public async Task<(WebUserDevice Device, string Token)> AddDeviceAsync(string userId, string? deviceName)
        {
            var token = TokenPrefix + Base64Url(RandomNumberGenerator.GetBytes(32));
            var device = new WebUserDevice
            {
                Name = string.IsNullOrWhiteSpace(deviceName) ? "App" : deviceName.Trim()[..Math.Min(deviceName.Trim().Length, 64)],
                TokenHash = Hash(token)
            };
            await _lock.WaitAsync();
            try
            {
                var user = _users.TryGetValue(userId, out var u) ? u.Clone()
                    // The administrator record is made with its first device.
                    : userId == WebUser.AdminId ? new WebUser { Id = WebUser.AdminId, Name = WebUser.AdminName } : null;
                if (user == null) throw new InvalidOperationException("Unknown user");
                user.Devices.Add(device);
                // Too many: the oldest unused go first.
                while (user.Devices.Count > MaxDevices)
                    user.Devices.Remove(user.Devices.OrderBy(d => d.LastUsedUtc ?? d.CreatedUtc).First());
                user.UpdatedUtc = DateTime.UtcNow;
                await Save(user);
                var next = _users.ToDictionary(kv => kv.Key, kv => kv.Value);
                next[user.Id] = user;
                Publish(next);
            }
            finally
            {
                _lock.Release();
            }
            _logger.LogInformation("Device {Device} signed in as {User}", device.Name, userId);
            RaiseChanged();
            return (device.Clone(), token);
        }

        public async Task<bool> RemoveDeviceAsync(string userId, string deviceId)
        {
            var removed = false;
            await MutateAsync(userId, u =>
            {
                removed = u.Devices.RemoveAll(d => d.Id == deviceId) > 0;
                return removed ? null : "Unknown device";
            });
            return removed;
        }

        public (WebUser User, WebUserDevice Device)? FindByToken(string? token)
        {
            if (string.IsNullOrEmpty(token) || !token.StartsWith(TokenPrefix, StringComparison.Ordinal)) return null;
            if (!_tokens.TryGetValue(Hash(token), out var entry)) return null;
            if (!_users.TryGetValue(entry.UserId, out var user) || user.Disabled) return null;
            var device = user.Devices.FirstOrDefault(d => d.Id == entry.DeviceId);
            if (device == null) return null;

            var now = DateTime.UtcNow;
            if (!_touched.TryGetValue(device.Id, out var last) || now - last > TouchInterval)
            {
                _touched[device.Id] = now;
                var userId = user.Id;
                var deviceId = device.Id;
                _ = Task.Run(() => MutateAsync(userId, u =>
                {
                    var d = u.Devices.FirstOrDefault(x => x.Id == deviceId);
                    if (d != null) d.LastUsedUtc = now;
                    return null;
                }, notify: false));
            }
            return (user.Clone(), device.Clone());
        }

        public async Task<(WebUser? User, string? Error)> CreateProfileAsync(string? name, string? pin)
        {
            var error = ValidateName(name) ?? (string.IsNullOrEmpty(pin) ? null : ValidatePin(pin));
            if (error != null) return (null, error);
            var user = new WebUser
            {
                Name = name!.Trim(),
                IsProfile = true,
                PinHash = string.IsNullOrEmpty(pin) ? null : WebPasswordHasher.Hash(pin)
            };
            await _lock.WaitAsync();
            try
            {
                if (FindByName(user.Name) != null) return (null, "A user or profile with that name already exists.");
                await Save(user);
                var next = _users.ToDictionary(kv => kv.Key, kv => kv.Value);
                next[user.Id] = user;
                Publish(next);
            }
            finally
            {
                _lock.Release();
            }
            _logger.LogInformation("Profile {Name} created", user.Name);
            RaiseChanged();
            return (user.Clone(), null);
        }

        public async Task<string?> SetPinAsync(string id, string? pin)
        {
            if (!string.IsNullOrEmpty(pin))
            {
                var error = ValidatePin(pin);
                if (error != null) return error;
            }
            var hash = string.IsNullOrEmpty(pin) ? null : WebPasswordHasher.Hash(pin);
            if (id == WebUser.AdminId && !_users.ContainsKey(id))
                await EnsureAdminRecordAsync();
            return await MutateAsync(id, u =>
            {
                if (!u.IsAdmin && !u.IsProfile) return "Only the administrator and its profiles have a PIN.";
                u.PinHash = hash;
                return null;
            });
        }

        public bool VerifyPin(string id, string? pin)
        {
            if (!_users.TryGetValue(id, out var user) || user.Disabled) return id == WebUser.AdminId && !_users.ContainsKey(id);
            if (!user.HasPin) return true;
            return !string.IsNullOrEmpty(pin) && WebPasswordHasher.Verify(user.PinHash, pin, out _);
        }

        public Task<string?> SetDeviceProfileAsync(string deviceId, string? profileId) =>
            MutateAsync(WebUser.AdminId, u =>
            {
                var device = u.Devices.FirstOrDefault(d => d.Id == deviceId);
                if (device == null) return "Unknown device";
                device.ProfileId = profileId;
                return null;
            });

        /// <summary>The administrator record exists from its first device or PIN.</summary>
        private async Task EnsureAdminRecordAsync()
        {
            await _lock.WaitAsync();
            try
            {
                if (_users.ContainsKey(WebUser.AdminId)) return;
                var admin = new WebUser { Id = WebUser.AdminId, Name = WebUser.AdminName };
                await Save(admin);
                var next = _users.ToDictionary(kv => kv.Key, kv => kv.Value);
                next[admin.Id] = admin;
                Publish(next);
            }
            finally
            {
                _lock.Release();
            }
        }

        public static string? ValidatePin(string? pin)
        {
            if (pin == null || pin.Length < MinPinLength || pin.Length > MaxPinLength || !pin.All(char.IsAsciiDigit))
                return $"The PIN must have between {MinPinLength} and {MaxPinLength} digits.";
            return null;
        }

        private WebUser? FindByName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var n = name.Trim();
            return _users.Values.FirstOrDefault(u => !u.IsAdmin && string.Equals(u.Name, n, StringComparison.OrdinalIgnoreCase));
        }

        public static string? ValidateName(string? name)
        {
            var n = name?.Trim() ?? string.Empty;
            if (n.Length < MinNameLength || n.Length > MaxNameLength)
                return $"The name must have between {MinNameLength} and {MaxNameLength} characters.";
            if (n.Any(char.IsControl))
                return "The name has invalid characters.";
            if (string.Equals(n, WebUser.AdminName, StringComparison.OrdinalIgnoreCase))
                return "That name is reserved for the administrator.";
            return null;
        }

        /// <summary>Changes a copy of the user, saves it and publishes it. <paramref name="change"/> returns an error to cancel.</summary>
        private async Task<string?> MutateAsync(string id, Func<WebUser, string?> change, bool notify = true)
        {
            await _lock.WaitAsync();
            try
            {
                if (!_users.TryGetValue(id, out var current)) return "Unknown user";
                var next = current.Clone();
                var error = change(next);
                if (error != null) return error;
                next.UpdatedUtc = DateTime.UtcNow;
                await Save(next);
                var all = _users.ToDictionary(kv => kv.Key, kv => kv.Value);
                all[id] = next;
                Publish(all);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not save the user {Id}", id);
                return "Could not save the user";
            }
            finally
            {
                _lock.Release();
            }
            if (notify) RaiseChanged();
            return null;
        }

        private async Task Save(WebUser user)
        {
            // The database first: when it fails nothing changes.
            if (_databaseAvailable) await _db.SaveWebUser(user);
        }

        private void Publish(Dictionary<string, WebUser> users)
        {
            var tokens = new Dictionary<string, (string, string)>();
            foreach (var u in users.Values)
                foreach (var d in u.Devices)
                    tokens[d.TokenHash] = (u.Id, d.Id);
            _users = users;
            _tokens = tokens;
        }

        private void RaiseChanged()
        {
            try { Changed?.Invoke(); } catch (Exception ex) { _logger.LogDebug(ex, "Users Changed handler failed"); }
        }

        private static string NewStamp() => Guid.NewGuid().ToString("N");

        public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

        private static string Base64Url(byte[] bytes) =>
            Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}

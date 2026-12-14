using Microsoft.AspNetCore.Mvc;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services.WebAuth;

namespace TelegramDownloader.Controllers.Api.V1
{
    /// <summary>
    /// The users of the server, for the administrator. Each one signs in with
    /// its name and password (web) or from an app (<c>POST /api/v1/web-auth/devices</c>),
    /// and has its own progress in the library. Users only exist while a web
    /// password is set.
    /// </summary>
    [Route("api/v1/users")]
    [Tags("Users")]
    public class UsersController : ApiV1ControllerBase
    {
        private readonly IWebUserService _users;
        private readonly IWebAuthService _auth;
        private readonly ILibraryDbService _library;
        private readonly ILogger<UsersController> _logger;

        public UsersController(IWebUserService users, IWebAuthService auth, ILibraryDbService library, ILogger<UsersController> logger)
        {
            _users = users;
            _auth = auth;
            _library = library;
            _logger = logger;
        }

        /// <summary>The users, by name (the administrator is not listed).</summary>
        [HttpGet]
        [ProducesResponseType(typeof(ApiResult<List<ApiUserDto>>), StatusCodes.Status200OK)]
        public IActionResult List()
        {
            if (!IsAdmin()) return NotAdmin();
            return OkResult(_users.Users.Select(ApiUserDto.From).ToList());
        }

        /// <summary>One user.</summary>
        [HttpGet("{id}")]
        [ProducesResponseType(typeof(ApiResult<ApiUserDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public IActionResult Get(string id)
        {
            if (!IsAdmin()) return NotAdmin();
            var user = Find(id);
            return user == null ? NotFoundResult("User not found") : OkResult(ApiUserDto.From(user));
        }

        /// <summary>Creates a user. It sees nothing until it is given permissions.</summary>
        /// <response code="400">Invalid or repeated name, or a password shorter than 8 characters.</response>
        /// <response code="409">No web password is set (<c>password_not_set</c>): set one first.</response>
        [HttpPost]
        [ProducesResponseType(typeof(ApiResult<ApiUserDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Create([FromBody] UserCreateRequest request)
        {
            if (!IsAdmin()) return NotAdmin();
            if (!_auth.PasswordSet)
                return ConflictResult("Set a web password before creating users", ApiErrorCodes.PasswordNotSet);
            var (user, error) = await _users.CreateAsync(request?.Name, request?.Password);
            if (user == null) return BadRequestResult(error ?? "Invalid user");
            return OkResult(ApiUserDto.From(user), "User created");
        }

        /// <summary>Creates a profile of the administrator (a child, for example), with an optional PIN.</summary>
        /// <remarks>
        /// A profile has no password: a browser or an app signed in as the
        /// administrator switches to it (<c>POST /api/v1/web-auth/profile</c>).
        /// It sees nothing until it is given permissions, like a user.
        /// </remarks>
        /// <response code="400">Invalid or repeated name, or a PIN that is not 4 to 8 digits.</response>
        /// <response code="409">No web password is set (<c>password_not_set</c>): set one first.</response>
        [HttpPost("profiles")]
        [ProducesResponseType(typeof(ApiResult<ApiUserDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> CreateProfile([FromBody] UserProfileCreateRequest request)
        {
            if (!IsAdmin()) return NotAdmin();
            if (!_auth.PasswordSet)
                return ConflictResult("Set a web password before creating profiles", ApiErrorCodes.PasswordNotSet);
            var (user, error) = await _users.CreateProfileAsync(request?.Name, request?.Pin);
            if (user == null) return BadRequestResult(error ?? "Invalid profile");
            return OkResult(ApiUserDto.From(user), "Profile created");
        }

        /// <summary>Whether the administrator has a PIN (asked when switching back to it from a profile).</summary>
        [HttpGet("default/pin")]
        [ProducesResponseType(typeof(ApiResult<UserPinStatusDto>), StatusCodes.Status200OK)]
        public IActionResult AdminPin()
        {
            if (!IsAdmin()) return NotAdmin();
            return OkResult(new UserPinStatusDto { HasPin = _users.Get(WebUser.AdminId)?.HasPin == true });
        }

        /// <summary>Sets or removes the PIN of a profile, or of the administrator (<c>default</c>).</summary>
        /// <response code="400">Not 4 to 8 digits, or the user is not a profile.</response>
        [HttpPut("{id}/pin")]
        [ProducesResponseType(typeof(ApiResult<UserPinStatusDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> SetPin(string id, [FromBody] UserPinRequest request)
        {
            if (!IsAdmin()) return NotAdmin();
            if (id != WebUser.AdminId && Find(id) == null) return NotFoundResult("User not found");
            var error = await _users.SetPinAsync(id, request?.Pin);
            if (error != null) return BadRequestResult(error);
            var hasPin = _users.Get(id)?.HasPin == true;
            return OkResult(new UserPinStatusDto { HasPin = hasPin }, hasPin ? "PIN saved" : "PIN removed");
        }

        /// <summary>Renames a user, or disables it (it cannot sign in and its sessions and apps stop working) or enables it again.</summary>
        [HttpPatch("{id}")]
        [ProducesResponseType(typeof(ApiResult<ApiUserDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Update(string id, [FromBody] UserUpdateRequest request)
        {
            if (!IsAdmin()) return NotAdmin();
            if (Find(id) == null) return NotFoundResult("User not found");
            var error = await _users.UpdateAsync(id, request?.Name, request?.Disabled);
            if (error != null) return BadRequestResult(error);
            return OkResult(ApiUserDto.From(_users.Get(id)!), "User saved");
        }

        /// <summary>Sets a new password: the web sessions of the user end (its apps stay signed in).</summary>
        [HttpPut("{id}/password")]
        [ProducesResponseType(typeof(ApiResult<ApiUserDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> SetPassword(string id, [FromBody] UserPasswordRequest request)
        {
            if (!IsAdmin()) return NotAdmin();
            if (Find(id) == null) return NotFoundResult("User not found");
            var error = await _users.SetPasswordAsync(id, request?.Password);
            if (error != null) return BadRequestResult(error, ApiErrorCodes.WeakPassword);
            return OkResult(ApiUserDto.From(_users.Get(id)!), "Password changed");
        }

        /// <summary>
        /// What the user may see: sections (<c>library</c>), the channels whose
        /// files it may browse and play, and the highest age of the library.
        /// Its apps and sessions get the change on their next request.
        /// </summary>
        /// <response code="400">An unknown section, or an age outside 0-21.</response>
        [HttpPut("{id}/permissions")]
        [ProducesResponseType(typeof(ApiResult<ApiUserDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> SetPermissions(string id, [FromBody] ApiUserPermissionsDto request)
        {
            if (!IsAdmin()) return NotAdmin();
            if (Find(id) == null) return NotFoundResult("User not found");
            if (request == null) return BadRequestResult("Body required");
            var unknown = (request.Sections ?? new()).FirstOrDefault(s => !UserSections.IsValid(s));
            if (unknown != null) return BadRequestResult($"Unknown section '{unknown}'. Valid: {string.Join(", ", UserSections.All)}");
            if (request.MaxAge is < 0 or > 21) return BadRequestResult("maxAge must be between 0 and 21, or null");
            var permissions = new WebUserPermissions
            {
                Sections = (request.Sections ?? new()).Distinct().ToList(),
                Channels = (request.Channels ?? new()).Distinct().ToList(),
                AllChannels = request.AllChannels,
                MaxAge = request.MaxAge,
                CanDownload = request.CanDownload
            };
            var error = await _users.SetPermissionsAsync(id, permissions);
            if (error != null) return BadRequestResult(error);
            return OkResult(ApiUserDto.From(_users.Get(id)!), "Permissions saved");
        }

        /// <summary>Signs an app of the user out.</summary>
        [HttpDelete("{id}/devices/{deviceId}")]
        [ProducesResponseType(typeof(ApiResult<ApiUserDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> RemoveDevice(string id, string deviceId)
        {
            if (!IsAdmin()) return NotAdmin();
            if (Find(id) == null) return NotFoundResult("User not found");
            if (!await _users.RemoveDeviceAsync(id, deviceId)) return NotFoundResult("Unknown device");
            return OkResult(ApiUserDto.From(_users.Get(id)!), "Signed out");
        }

        /// <summary>Deletes a user, with its progress in the library.</summary>
        [HttpDelete("{id}")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Delete(string id)
        {
            if (!IsAdmin()) return NotAdmin();
            if (Find(id) == null) return NotFoundResult("User not found");
            if (!await _users.DeleteAsync(id)) return NotFoundResult("User not found");
            try
            {
                await _library.DeleteWatchProfile(id);
                await _library.DeleteListsOfProfile(id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not remove the progress of the deleted user {Id}", id);
            }
            return OkEmpty("User deleted");
        }

        private WebUser? Find(string id) => id == WebUser.AdminId ? null : _users.Get(id);

        private bool IsAdmin() => HttpContext.GetCurrentUser().IsAdmin;

        private IActionResult NotAdmin() => ForbiddenResult("Only the administrator manages the users");
    }
}

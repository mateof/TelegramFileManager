using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using TelegramDownloader.Middleware;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services.WebAuth;

namespace TelegramDownloader.Controllers.Api.V1
{
    /// <summary>
    /// Password protection of the web UI: status, first password, sign in/out,
    /// password change/removal, the LAN bypass option and passkeys
    /// (<c>WebAuthController.Passkeys.cs</c>).
    /// </summary>
    /// <remarks>
    /// These endpoints never need the API key nor a Telegram session. The
    /// state-changing ones must carry <c>X-Requested-With: tfm</c> unless the
    /// API key is sent. See docs/api/authentication.md, "Web session".
    /// </remarks>
    [Route("api/v1/web-auth")]
    [Tags("Web session")]
    public partial class WebAuthController : ApiV1ControllerBase
    {
        private readonly IWebAuthService _auth;
        private readonly IPasskeyService _passkeys;
        private readonly IWebUserService _users;
        private readonly ILogger<WebAuthController> _logger;

        public WebAuthController(IWebAuthService auth, IPasskeyService passkeys, IWebUserService users, ILogger<WebAuthController> logger)
        {
            _auth = auth;
            _passkeys = passkeys;
            _users = users;
            _logger = logger;
        }

        /// <summary>Whether a password is set and how this request is authenticated.</summary>
        /// <remarks>
        /// The first call of the web app. Without a password (open mode) it also
        /// issues a session cookie to a same-origin browser, so the web app can
        /// use the API even when an API key is configured.
        /// </remarks>
        [HttpGet("status")]
        [ProducesResponseType(typeof(ApiResult<WebAuthStatusDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Status()
        {
            var signedIn = WebAuthSession.IsSignedIn(HttpContext);
            // The open-mode session is only for the local network
            if (!_auth.PasswordSet && !signedIn && !IsRemoteClient && IsSameOriginBrowser())
            {
                await WebAuthSession.SignInAsync(HttpContext, _auth, remember: false, openMode: true);
                signedIn = true;
            }
            return OkResult(BuildStatus(signedIn));
        }

        /// <summary>Sets the first web password and signs this browser in.</summary>
        /// <response code="400">The password is shorter than 8 characters (<c>weak_password</c>).</response>
        /// <response code="409">A password is already set (<c>password_already_set</c>).</response>
        [HttpPost("setup")]
        [ProducesResponseType(typeof(ApiResult<WebAuthStatusDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status409Conflict)]
        public async Task<IActionResult> Setup([FromBody] WebAuthSetupRequest request)
        {
            // Whoever reaches a server without password first would own it: the first
            // password is set from the local network only.
            if (!_auth.PasswordSet && IsRemoteClient)
            {
                _logger.LogWarning("Refused to set the first web password from {IP}: not on the local network", ClientIp);
                return StatusCode(StatusCodes.Status403Forbidden,
                    ApiResult.Fail(ApiErrorCodes.RemoteNeedsPassword, "The first web password can only be set from the local network"));
            }

            var result = await _auth.SetupAsync(request?.Password);
            switch (result.Outcome)
            {
                case WebAuthOutcome.AlreadySet:
                    return ConflictResult("A web password is already set", ApiErrorCodes.PasswordAlreadySet);
                case WebAuthOutcome.WeakPassword:
                    return BadRequestResult(result.Message ?? "Weak password", ApiErrorCodes.WeakPassword);
            }

            _logger.LogInformation("Web password set from {IP}", ClientIp);
            await WebAuthSession.SignInAsync(HttpContext, _auth, remember: false);
            return OkResult(BuildStatus(signedIn: true, CurrentUser.Admin), "Password set");
        }

        /// <summary>Signs in with the web password, or as a user with its name and password.</summary>
        /// <response code="401">Wrong name or password (<c>invalid_credentials</c>).</response>
        /// <response code="409">No password is set (<c>password_not_set</c>).</response>
        /// <response code="429">Too many wrong passwords from this IP (<c>too_many_attempts</c>); see <c>Retry-After</c>.</response>
        [HttpPost("login")]
        [ProducesResponseType(typeof(ApiResult<WebAuthStatusDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status429TooManyRequests)]
        public async Task<IActionResult> Login([FromBody] WebAuthLoginRequest request)
        {
            if (!_auth.PasswordSet)
                return ConflictResult("No web password is set", ApiErrorCodes.PasswordNotSet);

            if (TooManyAttempts(out var limited)) return limited!;

            if (!IsAdminName(request?.Username))
            {
                var user = _users.VerifyLogin(request!.Username, request.Password);
                if (user == null)
                {
                    RegisterFailure("user login");
                    return Unauthorized(ApiResult.Fail(ApiErrorCodes.InvalidCredentials, "Wrong name or password"));
                }
                // A user's own login never clears the failures of this IP: they may be
                // guesses of the administrator's password (only the administrator's password clears them).
                await WebAuthSession.SignInUserAsync(HttpContext, user, request.Remember);
                _logger.LogInformation("User {User} signed in from {IP}", user.Name, ClientIp);
                return OkResult(BuildStatus(signedIn: true, CurrentUser.From(user)));
            }

            if (!_auth.VerifyPassword(request?.Password))
            {
                RegisterFailure("login");
                return Unauthorized(ApiResult.Fail(ApiErrorCodes.InvalidCredentials, "Wrong password"));
            }

            _auth.RateLimiter.RegisterSuccess(RateKey);
            await WebAuthSession.SignInAsync(HttpContext, _auth, request?.Remember == true);
            _logger.LogInformation("Web sign-in from {IP}", ClientIp);
            return OkResult(BuildStatus(signedIn: true, CurrentUser.Admin));
        }

        /// <summary>Signs this browser out (removes the session cookie).</summary>
        [HttpPost("logout")]
        [ProducesResponseType(typeof(ApiResult<WebAuthStatusDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Logout()
        {
            await WebAuthSession.SignOutAsync(HttpContext);
            return OkResult(BuildStatus(signedIn: false, CurrentUser.Nobody));
        }

        /// <summary>Changes the web password. Signs out every other session.</summary>
        /// <response code="400">The new password is too short (<c>weak_password</c>).</response>
        /// <response code="401">Not authenticated, or wrong current password (<c>invalid_credentials</c>).</response>
        /// <response code="409">No password is set (<c>password_not_set</c>).</response>
        [HttpPost("password")]
        [ProducesResponseType(typeof(ApiResult<WebAuthStatusDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> ChangePassword([FromBody] WebAuthChangePasswordRequest request)
        {
            var me = HttpContext.GetCurrentUser();
            if (!me.IsAdmin) return await ChangeUserPassword(me, request);
            if (!IsAuthorized()) return NotAuthenticated();
            if (!_auth.PasswordSet) return ConflictResult("No web password is set", ApiErrorCodes.PasswordNotSet);
            if (TooManyAttempts(out var limited)) return limited!;

            var persistent = await CurrentCookieIsPersistent();
            var result = await _auth.ChangePasswordAsync(request?.CurrentPassword, request?.NewPassword);
            switch (result.Outcome)
            {
                case WebAuthOutcome.InvalidCredentials:
                    RegisterFailure("password change");
                    return Unauthorized(ApiResult.Fail(ApiErrorCodes.InvalidCredentials, "Wrong current password"));
                case WebAuthOutcome.WeakPassword:
                    return BadRequestResult(result.Message ?? "Weak password", ApiErrorCodes.WeakPassword);
                case WebAuthOutcome.NotSet:
                    return ConflictResult("No web password is set", ApiErrorCodes.PasswordNotSet);
            }

            _auth.RateLimiter.RegisterSuccess(RateKey);
            var signedIn = false;
            if (persistent.HasValue)
            {
                // Keep the caller signed in under the new security stamp.
                await WebAuthSession.SignInAsync(HttpContext, _auth, persistent.Value);
                signedIn = true;
            }
            return OkResult(BuildStatus(signedIn), "Password changed");
        }

        /// <summary>Removes the web password: the web UI is open again.</summary>
        /// <response code="401">Not authenticated, or wrong current password (<c>invalid_credentials</c>).</response>
        /// <response code="409">No password is set (<c>password_not_set</c>).</response>
        [HttpDelete("password")]
        [ProducesResponseType(typeof(ApiResult<WebAuthStatusDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> RemovePassword([FromBody] WebAuthRemovePasswordRequest request)
        {
            if (!IsAuthorized()) return NotAuthenticated();
            if (!_auth.PasswordSet) return ConflictResult("No web password is set", ApiErrorCodes.PasswordNotSet);
            if (TooManyAttempts(out var limited)) return limited!;

            var hadCookie = WebAuthSession.IsSignedIn(HttpContext);
            var result = await _auth.RemovePasswordAsync(request?.CurrentPassword);
            if (result.Outcome == WebAuthOutcome.InvalidCredentials)
            {
                RegisterFailure("password removal");
                return Unauthorized(ApiResult.Fail(ApiErrorCodes.InvalidCredentials, "Wrong current password"));
            }
            if (result.Outcome == WebAuthOutcome.NotSet)
                return ConflictResult("No web password is set", ApiErrorCodes.PasswordNotSet);

            _auth.RateLimiter.RegisterSuccess(RateKey);
            _logger.LogWarning("Web password removed from {IP}", ClientIp);
            if (hadCookie)
                // Open mode: keep this browser able to call the API.
                await WebAuthSession.SignInAsync(HttpContext, _auth, remember: false, openMode: true);
            return OkResult(BuildStatus(hadCookie), "Password removed");
        }

        /// <summary>Turns the "no password on the local network" option on or off.</summary>
        /// <remarks>
        /// The bypass applies only to requests that reach the server directly
        /// from a loopback/private address with no proxy header, addressed to a
        /// local host name (IP, <c>localhost</c>, single label, <c>.local</c>,
        /// <c>.lan</c>...). Through a reverse proxy the password is always needed.
        /// </remarks>
        [HttpPut("settings")]
        [ProducesResponseType(typeof(ApiResult<WebAuthStatusDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Settings([FromBody] WebAuthSettingsRequest request)
        {
            if (!IsAuthorized()) return NotAuthenticated();
            if (request == null) return BadRequestResult("Body required");

            await _auth.SetLanBypassAsync(request.LanBypassEnabled);
            _logger.LogInformation("Web LAN bypass set to {Value} from {IP}", request.LanBypassEnabled, ClientIp);
            return OkResult(BuildStatus(WebAuthSession.IsSignedIn(HttpContext)));
        }

        /// <summary>A user changes its own password: its other sessions end, its apps stay.</summary>
        private async Task<IActionResult> ChangeUserPassword(CurrentUser me, WebAuthChangePasswordRequest? request)
        {
            if (!IsSignedInUser(me)) return NotAuthenticated();
            if (TooManyAttempts(out var limited)) return limited!;
            if (_users.VerifyLogin(me.Name, request?.CurrentPassword) == null)
            {
                RegisterFailure("user password change");
                return Unauthorized(ApiResult.Fail(ApiErrorCodes.InvalidCredentials, "Wrong current password"));
            }
            var error = await _users.SetPasswordAsync(me.Id, request?.NewPassword);
            if (error != null) return BadRequestResult(error, ApiErrorCodes.WeakPassword);

            var persistent = await CurrentCookieIsPersistent();
            var user = _users.Get(me.Id);
            if (persistent.HasValue && user != null)
                await WebAuthSession.SignInUserAsync(HttpContext, user, persistent.Value);
            return OkResult(BuildStatus(persistent.HasValue, me), "Password changed");
        }

        /// <summary>Signs an app in: it gets a key of its own, to send like the server API key.</summary>
        /// <remarks>
        /// With the name and password of a user, the app sees what that user
        /// sees; with no name (or <c>admin</c>) and the web password, it is the
        /// administrator. The key is shown only in this answer and can be
        /// revoked from the list of devices.
        /// </remarks>
        /// <response code="401">Wrong name or password (<c>invalid_credentials</c>).</response>
        /// <response code="409">No web password is set (<c>password_not_set</c>): use the server API key.</response>
        /// <response code="429">Too many wrong passwords from this IP (<c>too_many_attempts</c>).</response>
        [HttpPost("devices")]
        [ProducesResponseType(typeof(ApiResult<WebAuthDeviceTokenDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> AddDevice([FromBody] WebAuthDeviceLoginRequest request)
        {
            if (!_auth.PasswordSet)
                return ConflictResult("No web password is set", ApiErrorCodes.PasswordNotSet);
            if (TooManyAttempts(out var limited)) return limited!;

            CurrentUser who;
            if (IsAdminName(request?.Username))
            {
                if (!_auth.VerifyPassword(request?.Password))
                {
                    RegisterFailure("device login");
                    return Unauthorized(ApiResult.Fail(ApiErrorCodes.InvalidCredentials, "Wrong name or password"));
                }
                who = CurrentUser.Admin;
            }
            else
            {
                var user = _users.VerifyLogin(request!.Username, request.Password);
                if (user == null)
                {
                    RegisterFailure("device login");
                    return Unauthorized(ApiResult.Fail(ApiErrorCodes.InvalidCredentials, "Wrong name or password"));
                }
                who = CurrentUser.From(user);
            }

            if (who.IsAdmin) _auth.RateLimiter.RegisterSuccess(RateKey);
            var (device, token) = await _users.AddDeviceAsync(who.Id, request?.DeviceName);
            _logger.LogInformation("App {Device} signed in as {User} from {IP}", device.Name, who.Name, ClientIp);
            return OkResult(new WebAuthDeviceTokenDto
            {
                Token = token,
                Device = ApiUserDeviceDto.From(device),
                User = UserDto(who)
            });
        }

        /// <summary>The apps signed in as the user of this request.</summary>
        [HttpGet("devices")]
        [ProducesResponseType(typeof(ApiResult<List<ApiUserDeviceDto>>), StatusCodes.Status200OK)]
        public IActionResult Devices()
        {
            var me = HttpContext.GetCurrentUser();
            if (!(me.IsAdmin ? IsAuthorized() : IsSignedInUser(me))) return NotAuthenticated();
            var current = _users.FindByToken(WebAccessMiddleware.ProvidedApiKey(Request))?.Device.Id;
            var devices = _users.Get(me.Id)?.Devices ?? new List<WebUserDevice>();
            return OkResult(devices.OrderByDescending(d => d.LastUsedUtc ?? d.CreatedUtc).Select(d => ApiUserDeviceDto.From(d, current)).ToList());
        }

        /// <summary>Signs an app of the user of this request out; <c>current</c> is the app making the request.</summary>
        [HttpDelete("devices/{deviceId}")]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResult<object>), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> RemoveDevice(string deviceId)
        {
            var me = HttpContext.GetCurrentUser();
            if (deviceId == "current")
            {
                var found = _users.FindByToken(WebAccessMiddleware.ProvidedApiKey(Request));
                if (found == null) return NotFoundResult("This request was not made with the key of an app");
                await _users.RemoveDeviceAsync(found.Value.User.Id, found.Value.Device.Id);
                return OkEmpty("Signed out");
            }
            if (!(me.IsAdmin ? IsAuthorized() : IsSignedInUser(me))) return NotAuthenticated();
            return await _users.RemoveDeviceAsync(me.Id, deviceId)
                ? OkEmpty("Signed out")
                : NotFoundResult("Unknown device");
        }

        // --- helpers -----------------------------------------------------------

        private static bool IsAdminName(string? name) =>
            string.IsNullOrWhiteSpace(name) || string.Equals(name.Trim(), WebUser.AdminName, StringComparison.OrdinalIgnoreCase);

        /// <summary>A user (not the administrator) signed in with its cookie or one of its apps.</summary>
        private bool IsSignedInUser(CurrentUser me)
        {
            var decision = HttpContext.GetWebAccess();
            return !me.IsAdmin && !ReferenceEquals(me, CurrentUser.Nobody) && decision is { Allowed: true }
                   && decision.Method is AccessMethod.Cookie or AccessMethod.ApiKey;
        }

        private static WebAuthUserDto UserDto(CurrentUser user) => new()
        {
            Id = user.Id,
            Name = user.Name,
            IsAdmin = user.IsAdmin,
            IsProfile = user.IsProfile,
            CanDownload = user.CanDownload,
            Permissions = user.IsAdmin ? null : ApiUserPermissionsDto.From(user.Permissions)
        };

        private string ClientIp
        {
            get
            {
                var ip = HttpContext.Connection.RemoteIpAddress;
                return ip == null ? "unknown" : NetworkRules.Normalize(ip).ToString();
            }
        }

        /// <summary>Key of the login rate limiter: the IPv4 address, or the /64 of an IPv6 one (a host owns the whole /64).</summary>
        private string RateKey => NetworkRules.RateLimitKey(HttpContext.Connection.RemoteIpAddress);

        private WebAuthStatusDto BuildStatus(bool signedIn, CurrentUser? user = null)
        {
            user ??= HttpContext.GetCurrentUser();
            var adminAccount = MayUseProfiles(signedIn, user);
            var request = HttpContext.GetWebAccessRequest();
            var lanActive = request != null && WebAccessPolicy.LanBypassApplies(new WebAccessRequest
            {
                Path = request.Path,
                Method = request.Method,
                Scheme = request.Scheme,
                Host = request.Host,
                Port = request.Port,
                PasswordSet = _auth.PasswordSet,
                LanBypassEnabled = _auth.LanBypassEnabled,
                TcpRemoteAddress = request.TcpRemoteAddress,
                ProxyHeadersPresent = request.ProxyHeadersPresent,
                Origin = request.Origin,
                SecFetchSite = request.SecFetchSite
            });

            var passkeyCount = _auth.PasswordSet ? _auth.Passkeys.Count : 0;
            return new WebAuthStatusDto
            {
                PasswordSet = _auth.PasswordSet,
                Authenticated = signedIn,
                LanBypassEnabled = _auth.LanBypassEnabled,
                LanBypassActive = lanActive,
                PasskeyCount = passkeyCount,
                PasskeysAvailable = passkeyCount > 0 && RelyingParty().Supported,
                User = ReferenceEquals(user, CurrentUser.Nobody) ? null : UserDto(user),
                HasProfiles = adminAccount && _users.Profiles.Count > 0,
                ProfileId = !adminAccount ? null : user.IsAdmin ? WebUser.AdminId : user.IsProfile ? user.Id : null
            };
        }

        /// <summary>
        /// Profiles only exist with a password, for a browser signed in as the
        /// administrator (also while it uses one of its profiles) or an app of
        /// the administrator. The server API key and the local network bypass
        /// have nowhere to keep the profile in use.
        /// </summary>
        private bool MayUseProfiles(bool signedIn, CurrentUser user)
        {
            if (!_auth.PasswordSet) return false;
            var method = HttpContext.GetWebAccess()?.Method;
            if (method == AccessMethod.ApiKey)
                return WebAccessMiddleware.IsAdminAccount(HttpContext, _users, out var device) && device != null;
            if (!signedIn) return false;
            // Just signed in (the cookie arrives with the answer).
            if (method != AccessMethod.Cookie) return ReferenceEquals(user, CurrentUser.Admin);
            return WebAccessMiddleware.IsAdminAccount(HttpContext, _users, out _);
        }

        /// <summary>
        /// "Authenticated" for the protected web-auth endpoints: with a password,
        /// any credential of the access policy (cookie, API key, LAN bypass);
        /// without one, the same rule as the rest of the API (cookie or key, or
        /// nothing when no API key is configured).
        /// </summary>
        private bool IsAuthorized()
        {
            var decision = HttpContext.GetWebAccess();
            if (decision == null || !decision.Allowed) return false;
            // Only the administrator manages the password, the LAN option and the passkeys.
            if (!HttpContext.GetCurrentUser().IsAdmin) return false;
            if (_auth.PasswordSet)
                return decision.Method is AccessMethod.Cookie or AccessMethod.ApiKey or AccessMethod.Lan;
            return decision.Method is AccessMethod.Cookie or AccessMethod.ApiKey
                   || string.IsNullOrEmpty(WebAccessMiddleware.ConfiguredApiKey());
        }

        private IActionResult NotAuthenticated() =>
            Unauthorized(ApiResult.Fail(ApiErrorCodes.Unauthorized, "Authentication required"));

        private bool TooManyAttempts(out IActionResult? result)
        {
            result = null;
            if (_auth.RateLimiter.IsAllowed(RateKey, out var retryAfter)) return false;

            var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            Response.Headers.RetryAfter = seconds.ToString();
            result = StatusCode(StatusCodes.Status429TooManyRequests,
                ApiResult.Fail(ApiErrorCodes.TooManyAttempts, "Too many wrong passwords, try again later", $"retryAfterSeconds={seconds}"));
            return true;
        }

        private void RegisterFailure(string operation)
        {
            var locked = _auth.RateLimiter.RegisterFailure(RateKey);
            _logger.LogWarning("Wrong web password ({Operation}) from {IP}{Locked}", operation, ClientIp,
                locked ? "; IP temporarily locked out" : string.Empty);
        }

        /// <summary>Null when the caller has no cookie session, else whether it is persistent.</summary>
        private async Task<bool?> CurrentCookieIsPersistent()
        {
            if (!WebAuthSession.IsSignedIn(HttpContext)) return null;
            var result = await HttpContext.AuthenticateAsync(WebAuthSession.Scheme);
            return result.Succeeded ? result.Properties?.IsPersistent ?? false : null;
        }

        /// <summary>A request made by a page of this server (or typed in the address bar).</summary>
        /// <summary>The client is outside the local network (see <see cref="WebAccessRequest.RemoteClient"/>); unknown = remote.</summary>
        private bool IsRemoteClient => HttpContext.GetWebAccessRequest()?.RemoteClient ?? true;

        private bool IsSameOriginBrowser()
        {
            var site = Request.Headers["Sec-Fetch-Site"].ToString();
            if (!string.IsNullOrEmpty(site))
                return site.Equals("same-origin", StringComparison.OrdinalIgnoreCase)
                       || site.Equals("none", StringComparison.OrdinalIgnoreCase);
            var origin = Request.Headers.Origin.ToString();
            return string.IsNullOrEmpty(origin)
                   || WebAccessPolicy.IsSameOrigin(origin, Request.Scheme, Request.Host.Host, Request.Host.Port);
        }
    }
}

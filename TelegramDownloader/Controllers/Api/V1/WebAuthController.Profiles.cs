using Microsoft.AspNetCore.Mvc;
using TelegramDownloader.Middleware;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services.WebAuth;

namespace TelegramDownloader.Controllers.Api.V1
{
    /// <summary>
    /// Profiles of the administrator ("Who is watching?"): a browser or an app
    /// signed in as the administrator switches between the administrator and
    /// its profiles, each with its own permissions and progress, and with an
    /// optional PIN. Profiles are managed in <c>/api/v1/users</c>.
    /// </summary>
    public partial class WebAuthController
    {
        /// <summary>The profiles this browser or app may switch to, and the one in use.</summary>
        /// <remarks>
        /// Only for the administrator's account: a browser signed in with the
        /// web password or a passkey (whatever profile it uses now) or an app
        /// signed in as the administrator.
        /// </remarks>
        /// <response code="401">Not the administrator's account.</response>
        [HttpGet("profiles")]
        [ProducesResponseType(typeof(ApiResult<WebAuthProfilesDto>), StatusCodes.Status200OK)]
        public IActionResult Profiles()
        {
            if (!MayUseProfiles(WebAuthSession.IsSignedIn(HttpContext), HttpContext.GetCurrentUser()))
                return NotAuthenticated();
            var me = HttpContext.GetCurrentUser();
            var admin = _users.Get(WebUser.AdminId);
            var profiles = new List<WebAuthProfileDto>
            {
                new() { Id = WebUser.AdminId, Name = WebUser.AdminName, IsAdmin = true, HasPin = admin?.HasPin == true }
            };
            profiles.AddRange(_users.Profiles.Where(p => !p.Disabled)
                .Select(p => new WebAuthProfileDto { Id = p.Id, Name = p.Name, HasPin = p.HasPin }));
            return OkResult(new WebAuthProfilesDto
            {
                Profiles = profiles,
                ActiveId = me.IsAdmin ? WebUser.AdminId : me.IsProfile ? me.Id : null
            });
        }

        /// <summary>Switches this browser or app to a profile (or back to the administrator).</summary>
        /// <remarks>
        /// Asks for the PIN of the profile chosen when it has one; going back to
        /// the administrator asks for the administrator's PIN. A browser keeps
        /// the profile in its session cookie; an app keeps it with its key.
        /// </remarks>
        /// <response code="401">Not the administrator's account, or a wrong PIN (<c>invalid_pin</c>).</response>
        /// <response code="404">Unknown profile.</response>
        /// <response code="429">Too many wrong PINs for that profile (<c>too_many_attempts</c>); see <c>Retry-After</c>.</response>
        [HttpPost("profile")]
        [ProducesResponseType(typeof(ApiResult<WebAuthStatusDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> SelectProfile([FromBody] WebAuthSelectProfileRequest request)
        {
            var signedIn = WebAuthSession.IsSignedIn(HttpContext);
            if (!MayUseProfiles(signedIn, HttpContext.GetCurrentUser())) return NotAuthenticated();
            WebAccessMiddleware.IsAdminAccount(HttpContext, _users, out var device);

            var id = string.IsNullOrWhiteSpace(request?.ProfileId) ? WebUser.AdminId : request.ProfileId.Trim();
            WebUser? profile = null;
            if (id != WebUser.AdminId)
            {
                profile = _users.Get(id);
                if (profile is not { IsProfile: true, Disabled: false }) return NotFoundResult("Profile not found");
            }

            // Per profile, not per address: the family shares one.
            var limiterKey = "pin:" + id;
            if (!_auth.RateLimiter.IsAllowed(limiterKey, out var retryAfter))
            {
                var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
                Response.Headers.RetryAfter = seconds.ToString();
                return StatusCode(StatusCodes.Status429TooManyRequests,
                    ApiResult.Fail(ApiErrorCodes.TooManyAttempts, "Too many wrong PINs, try again later", $"retryAfterSeconds={seconds}"));
            }
            if (!_users.VerifyPin(id, request?.Pin))
            {
                _auth.RateLimiter.RegisterFailure(limiterKey);
                _logger.LogWarning("Wrong PIN for the profile {Profile} from {IP}", profile?.Name ?? WebUser.AdminName, ClientIp);
                return Unauthorized(ApiResult.Fail(ApiErrorCodes.InvalidPin, "Wrong PIN"));
            }
            _auth.RateLimiter.RegisterSuccess(limiterKey);

            var profileId = profile?.Id;
            if (device != null)
            {
                var error = await _users.SetDeviceProfileAsync(device.Id, profileId);
                if (error != null) return BadRequestResult(error);
            }
            else
            {
                var persistent = await CurrentCookieIsPersistent();
                await WebAuthSession.SignInAsync(HttpContext, _auth, persistent ?? false, profileId: profileId);
            }

            var now = profile == null ? CurrentUser.Admin : CurrentUser.From(profile);
            _logger.LogInformation("Switched to the profile {Profile} from {IP}", now.Name, ClientIp);
            var status = BuildStatus(signedIn: true, now);
            // The answer is the profile now in use, whatever this request was made as.
            status.HasProfiles = _users.Profiles.Count > 0;
            status.ProfileId = profileId ?? WebUser.AdminId;
            return OkResult(status);
        }
    }
}

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using TelegramDownloader.Models;

namespace TelegramDownloader.Services.WebAuth
{
    /// <summary>
    /// Cookie session of the web UI: scheme registration, sign-in/out and the
    /// security stamp check that signs out every session when the password
    /// changes.
    /// </summary>
    public static class WebAuthSession
    {
        public const string Scheme = "TfmWeb";
        public const string CookieName = "tfm_session";
        public const string StampClaim = "tfm:stamp";
        /// <summary><c>password</c> (signed in with the password) or <c>open</c> (issued without password, open mode).</summary>
        public const string ModeClaim = "tfm:mode";
        /// <summary>Id of the user of a session that is not the administrator's.</summary>
        public const string UserClaim = "tfm:user";
        /// <summary>Security stamp of that user when it signed in.</summary>
        public const string UserStampClaim = "tfm:ustamp";
        /// <summary>A session of the administrator using one of its profiles: the id of the profile.</summary>
        public const string ProfileClaim = "tfm:profile";

        /// <summary>"Remember me": persistent cookie.</summary>
        public static readonly TimeSpan RememberLifetime = TimeSpan.FromDays(30);
        /// <summary>Otherwise: browser-session cookie, idle timeout (sliding).</summary>
        public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(12);

        public static IServiceCollection AddWebAuthentication(this IServiceCollection services)
        {
            services.AddAuthentication(Scheme)
                .AddCookie(Scheme, o =>
                {
                    o.Cookie.Name = CookieName;
                    o.Cookie.HttpOnly = true;
                    o.Cookie.SameSite = SameSiteMode.Strict;
                    // Secure when the request is HTTPS (behind a trusted proxy the
                    // scheme comes from X-Forwarded-Proto).
                    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                    o.Cookie.Path = "/";
                    o.Cookie.IsEssential = true;
                    o.SlidingExpiration = true;
                    o.ExpireTimeSpan = RememberLifetime;

                    // Access is decided by WebAccessMiddleware; never redirect
                    // API calls to a login page.
                    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
                    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
                    o.Events.OnValidatePrincipal = async ctx =>
                    {
                        var auth = ctx.HttpContext.RequestServices.GetRequiredService<IWebAuthService>();
                        var userId = ctx.Principal?.FindFirst(UserClaim)?.Value;
                        bool valid;
                        if (!string.IsNullOrEmpty(userId))
                        {
                            // A user session: the user still exists, is enabled and kept
                            // its password; users only exist while there is a web password.
                            var user = ctx.HttpContext.RequestServices.GetRequiredService<IWebUserService>().Get(userId);
                            var userStamp = ctx.Principal?.FindFirst(UserStampClaim)?.Value;
                            valid = auth.PasswordSet && user != null && !user.Disabled && !user.IsAdmin
                                    && userStamp != null && userStamp == user.SecurityStamp;
                        }
                        else
                        {
                            var stamp = ctx.Principal?.FindFirst(StampClaim)?.Value;
                            var mode = ctx.Principal?.FindFirst(ModeClaim)?.Value;
                            // Open-mode cookies stop working as soon as a password is set
                            // (the stamp changes too, this is belt and braces).
                            valid = stamp != null && stamp == auth.SecurityStamp
                                    && (mode != "open" || !auth.PasswordSet);
                            // A profile deleted or disabled meanwhile: sign in again, never
                            // carry on as the administrator.
                            var profileId = ctx.Principal?.FindFirst(ProfileClaim)?.Value;
                            if (valid && !string.IsNullOrEmpty(profileId))
                            {
                                var profile = ctx.HttpContext.RequestServices.GetRequiredService<IWebUserService>().Get(profileId);
                                valid = profile is { IsProfile: true, Disabled: false };
                            }
                        }
                        if (!valid)
                        {
                            ctx.RejectPrincipal();
                            await ctx.HttpContext.SignOutAsync(Scheme);
                        }
                    };
                });
            return services;
        }

        /// <summary>Signs the administrator in, using <paramref name="profileId"/> when given.</summary>
        public static Task SignInAsync(HttpContext context, IWebAuthService auth, bool remember, bool openMode = false, string? profileId = null)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.Name, "web"),
                new Claim(StampClaim, auth.SecurityStamp),
                new Claim(ModeClaim, openMode ? "open" : "password")
            };
            if (!string.IsNullOrEmpty(profileId)) claims.Add(new Claim(ProfileClaim, profileId));
            var identity = new ClaimsIdentity(claims, Scheme);

            var now = DateTimeOffset.UtcNow;
            var props = new AuthenticationProperties
            {
                IsPersistent = remember,
                IssuedUtc = now,
                // The cookie handler keeps (expires - issued) when it slides, so
                // this is the idle timeout of each kind of session.
                ExpiresUtc = now + (remember ? RememberLifetime : SessionLifetime),
                AllowRefresh = true
            };
            return context.SignInAsync(Scheme, new ClaimsPrincipal(identity), props);
        }

        /// <summary>Signs in a user that is not the administrator.</summary>
        public static Task SignInUserAsync(HttpContext context, WebUser user, bool remember)
        {
            var identity = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, user.Name),
                new Claim(UserClaim, user.Id),
                new Claim(UserStampClaim, user.SecurityStamp),
                new Claim(ModeClaim, "user")
            }, Scheme);

            var now = DateTimeOffset.UtcNow;
            var props = new AuthenticationProperties
            {
                IsPersistent = remember,
                IssuedUtc = now,
                ExpiresUtc = now + (remember ? RememberLifetime : SessionLifetime),
                AllowRefresh = true
            };
            return context.SignInAsync(Scheme, new ClaimsPrincipal(identity), props);
        }

        public static Task SignOutAsync(HttpContext context) => context.SignOutAsync(Scheme);

        public static bool IsSignedIn(HttpContext context) =>
            context.User?.Identities.Any(i => i.IsAuthenticated && i.AuthenticationType == Scheme) == true;
    }
}

using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Controllers;
using TelegramDownloader.Controllers.Api.V1;
using TelegramDownloader.Data;
using TelegramDownloader.Data.db;
using TelegramDownloader.Middleware;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services.WebAuth;

namespace Test
{
    /// <summary>The fixes of the security review before exposing the server to the internet.</summary>
    public class SecurityHardeningTest
    {
        // --- no web password: only the local network --------------------------------

        private static WebAccessRequest OpenMode(string path, bool remote, string? key = null, string? configuredKey = null) => new()
        {
            Path = path,
            PasswordSet = false,
            RemoteClient = remote,
            ProvidedApiKey = key,
            ConfiguredApiKey = configuredKey
        };

        [TestCase("/api/file/GetFile/a.mkv")]
        [TestCase("/local/Music/a.mp3")]
        [TestCase("/api/v1/channels")]
        [TestCase("/api-docs/index.html")]
        [TestCase("/hubs/events")]
        public void WithoutAPasswordNothingIsOpenFromOutsideTheLocalNetwork(string path)
        {
            var d = WebAccessPolicy.Evaluate(OpenMode(path, remote: true));
            Assert.Multiple(() =>
            {
                Assert.That(d.Allowed, Is.False);
                Assert.That(d.Failure, Is.EqualTo(AccessFailure.RemoteNeedsPassword));
                // The local network keeps the open mode
                Assert.That(WebAccessPolicy.Evaluate(OpenMode(path, remote: false)).Allowed, Is.True);
            });
        }

        [Test]
        public void FromOutsideTheApiKeyStillWorksWithoutAPassword()
        {
            Assert.Multiple(() =>
            {
                Assert.That(WebAccessPolicy.Evaluate(OpenMode("/api/v1/channels", true, "k1", "k1")).Method, Is.EqualTo(AccessMethod.ApiKey));
                Assert.That(WebAccessPolicy.Evaluate(OpenMode("/api/v1/channels", true, null, "k1")).Failure, Is.EqualTo(AccessFailure.ApiKeyRequired));
                Assert.That(WebAccessPolicy.Evaluate(OpenMode("/api/v1/channels", true, "nope", "k1")).Failure, Is.EqualTo(AccessFailure.InvalidApiKey));
            });
        }

        [Test]
        public void FromOutsideTheWebAuthEndpointsAnswerAsNobody()
        {
            var d = WebAccessPolicy.Evaluate(OpenMode("/api/v1/web-auth/status", remote: true));
            Assert.That(d.Allowed, Is.True);
            Assert.That(d.Method, Is.EqualTo(AccessMethod.None));
            // The web app itself still loads, to explain it
            Assert.That(WebAccessPolicy.Evaluate(OpenMode("/app/", remote: true)).Allowed, Is.True);
        }

        // --- web-auth: first password, open cookie, passkeys of a profile, lockout ---

        private WebAuthService _auth = null!;
        private WebUserService _users = null!;
        private ServiceProvider _services = null!;
        private string _mirror = null!;
        private const string Password = "correct-horse-1";

        private async Task NewServer(bool withPassword)
        {
            _mirror = Path.Combine(Path.GetTempPath(), $"tfm-security-{Guid.NewGuid():N}.json");
            _auth = new WebAuthService(DispatchProxy.Create<IDbService, WebAuthServiceTest.FakeDb>(), NullLogger<WebAuthService>.Instance, _mirror);
            await _auth.LoadAsync(true);
            if (withPassword) await _auth.SetupAsync(Password);
            _users = new WebUserService(DispatchProxy.Create<IDbService, WebAuthServiceTest.FakeDb>(), NullLogger<WebUserService>.Instance);
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDataProtection();
            services.AddSingleton<IWebAuthService>(_auth);
            services.AddSingleton<IWebUserService>(_users);
            WebAuthSession.AddWebAuthentication(services);
            _services = services.BuildServiceProvider();
        }

        [TearDown]
        public void TearDown()
        {
            _services?.Dispose();
            if (_mirror != null && File.Exists(_mirror)) File.Delete(_mirror);
        }

        private WebAuthController Controller(bool remote, string ip = "203.0.113.7", Action<DefaultHttpContext>? setup = null)
        {
            var ctx = new DefaultHttpContext { RequestServices = _services };
            ctx.Request.Scheme = "https";
            ctx.Request.Host = new HostString("tfm.example.com");
            ctx.Connection.RemoteIpAddress = IPAddress.Parse(ip);
            ctx.Items[WebAccessMiddleware.DecisionItemKey] = WebAccessDecision.Allow(AccessMethod.None, WebPathKind.WebAuth);
            ctx.Items[WebAccessMiddleware.RequestItemKey] = new WebAccessRequest { Path = "/api/v1/web-auth", PasswordSet = _auth.PasswordSet, RemoteClient = remote };
            ctx.Items[CurrentUserHttpContextExtensions.ItemKey] = CurrentUser.Nobody;
            setup?.Invoke(ctx);
            return new WebAuthController(_auth, new PasskeyService(_auth, NullLogger<PasskeyService>.Instance), _users, NullLogger<WebAuthController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = ctx }
            };
        }

        private static int Status(IActionResult r) => r is ObjectResult o ? o.StatusCode ?? 200 : throw new InvalidOperationException(r.GetType().Name);
        private static string? Code(IActionResult r) => r is ObjectResult { Value: ApiResult res } ? res.Error?.Code : null;

        [Test]
        public async Task TheFirstPasswordIsOnlySetFromTheLocalNetwork()
        {
            await NewServer(withPassword: false);
            var remote = await Controller(remote: true).Setup(new WebAuthSetupRequest { Password = "attacker-123" });
            Assert.That(Status(remote), Is.EqualTo(403));
            Assert.That(Code(remote), Is.EqualTo(ApiErrorCodes.RemoteNeedsPassword));
            Assert.That(_auth.PasswordSet, Is.False);

            var local = await Controller(remote: false, ip: "192.168.1.20").Setup(new WebAuthSetupRequest { Password = Password });
            Assert.That(Status(local), Is.EqualTo(200));
            Assert.That(_auth.PasswordSet, Is.True);
        }

        [Test]
        public async Task TheOpenSessionIsNotGivenOutsideTheLocalNetwork()
        {
            await NewServer(withPassword: false);
            var controller = Controller(remote: true);
            await controller.Status();
            Assert.That(controller.HttpContext.Response.Headers.SetCookie.ToString(), Does.Not.Contain(WebAuthSession.CookieName));

            var local = Controller(remote: false, ip: "192.168.1.20");
            await local.Status();
            Assert.That(local.HttpContext.Response.Headers.SetCookie.ToString(), Does.Contain(WebAuthSession.CookieName));
        }

        private WebAuthController AdminBrowser(string? profileId) => Controller(remote: true, setup: ctx =>
        {
            ctx.Items[WebAccessMiddleware.DecisionItemKey] = WebAccessDecision.Allow(AccessMethod.Cookie, WebPathKind.WebAuth);
            var claims = new List<Claim>
            {
                new(ClaimTypes.Name, "web"),
                new(WebAuthSession.StampClaim, _auth.SecurityStamp),
                new(WebAuthSession.ModeClaim, "password")
            };
            if (profileId != null) claims.Add(new Claim(WebAuthSession.ProfileClaim, profileId));
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity(claims, WebAuthSession.Scheme));
            ctx.Items[CurrentUserHttpContextExtensions.ItemKey] = WebAccessMiddleware.ProfileOrAdmin(profileId, _users);
        });

        [Test]
        public async Task AProfileCannotManageThePasskeysOfTheAdministrator()
        {
            await NewServer(withPassword: true);
            var (leo, _) = await _users.CreateProfileAsync("Leo", null);

            var asProfile = AdminBrowser(leo!.Id).PasskeyList();
            Assert.That(Status(asProfile), Is.EqualTo(403));
            Assert.That(Code(asProfile), Is.EqualTo(ApiErrorCodes.SessionRequired));
            Assert.That(Status(AdminBrowser(null).PasskeyList()), Is.EqualTo(200));
        }

        [Test]
        public async Task SigningInAsAUserDoesNotClearTheFailuresOfTheAdministratorPassword()
        {
            await NewServer(withPassword: true);
            var (user, error) = await _users.CreateAsync("ana", "ana-password-1");
            Assert.That(error, Is.Null);

            for (var i = 0; i < LoginRateLimiter.MaxFailures; i++)
                await Controller(remote: true).Login(new WebAuthLoginRequest { Password = "guess-" + i });
            var own = await Controller(remote: true).Login(new WebAuthLoginRequest { Username = "ana", Password = "ana-password-1" });
            Assert.That(Status(own), Is.EqualTo(200));

            // One more guess locks the address out, as if the user had not signed in
            await Controller(remote: true).Login(new WebAuthLoginRequest { Password = "guess-x" });
            var next = await Controller(remote: true).Login(new WebAuthLoginRequest { Password = Password });
            Assert.That(Status(next), Is.EqualTo(429));
        }

        [Test]
        public void IPv6ClientsAreCountedByTheirSlash64()
        {
            Assert.Multiple(() =>
            {
                Assert.That(NetworkRules.RateLimitKey(IPAddress.Parse("2001:db8:1:2:aaaa::1")),
                    Is.EqualTo(NetworkRules.RateLimitKey(IPAddress.Parse("2001:db8:1:2:bbbb::9"))));
                Assert.That(NetworkRules.RateLimitKey(IPAddress.Parse("2001:db8:1:2::1")),
                    Is.Not.EqualTo(NetworkRules.RateLimitKey(IPAddress.Parse("2001:db8:1:3::1"))));
                Assert.That(NetworkRules.RateLimitKey(IPAddress.Parse("::ffff:203.0.113.7")), Is.EqualTo("203.0.113.7"));
                Assert.That(NetworkRules.RateLimitKey(null), Is.EqualTo("unknown"));
            });
        }

        // --- WebDAV ---------------------------------------------------------------------

        private static string Basic(string user, string pass) => "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{pass}"));

        [Test]
        public void WebDavWithoutAUserOnlyAnswersTheLocalNetwork()
        {
            var limiter = new LoginRateLimiter();
            Assert.Multiple(() =>
            {
                Assert.That(WebDavAccess.IsAuthorized(null, null, null, genuinelyLocal: false, "ip", limiter), Is.False);
                Assert.That(WebDavAccess.IsAuthorized("", null, null, genuinelyLocal: true, "ip", limiter), Is.True);
            });
        }

        [Test]
        public void WebDavChecksTheUserAndLocksOutGuessing()
        {
            var limiter = new LoginRateLimiter();
            Assert.That(WebDavAccess.IsAuthorized("me", "secret", Basic("me", "secret"), false, "ip", limiter), Is.True);
            Assert.That(WebDavAccess.IsAuthorized("me", "secret", Basic("me", "nope"), true, "ip", limiter), Is.False);
            Assert.That(WebDavAccess.IsAuthorized("me", "secret", null, false, "ip", limiter), Is.False);

            for (var i = 0; i < LoginRateLimiter.MaxFailures; i++)
                WebDavAccess.IsAuthorized("me", "secret", Basic("me", "guess" + i), false, "ip", limiter);
            // Locked: even the right password waits
            Assert.That(WebDavAccess.IsAuthorized("me", "secret", Basic("me", "secret"), false, "ip", limiter), Is.False);
            Assert.That(WebDavAccess.IsAuthorized("me", "secret", Basic("me", "secret"), false, "other", limiter), Is.True);
        }

        // --- paths --------------------------------------------------------------------

        [TestCase("a/../../x", "a_.._.._x")]
        [TestCase("..", "_")]
        [TestCase(".", "_")]
        [TestCase("-100-5-\\..\\..\\evil.bat", "-100-5-_.._.._evil.bat")]
        [TestCase("C:evil.dll", "C_evil.dll")]
        [TestCase("123-45-Película (2020).mkv", "123-45-Película (2020).mkv")]
        public void TempCacheNamesAreOneSafeName(string name, string expected)
        {
            Assert.That(FileService.TempCacheName(name), Is.EqualTo(expected));
            var root = Path.GetFullPath(Path.Combine(FileService.TEMPDIR, "_temp"));
            Assert.That(Path.GetDirectoryName(Path.GetFullPath(FileService.TempCachePath(name))), Is.EqualTo(root));
        }

        [TestCase("-1001234567890", true)]
        [TestCase("1234567890", true)]
        [TestCase("C:\\Users\\x", false)]
        [TestCase("/home/user", false)]
        [TestCase("../..", false)]
        [TestCase("", false)]
        public void StrmChannelIdsAreNeverPaths(string id, bool ok) =>
            Assert.That(FileService.IsChannelDbName(id), Is.EqualTo(ok));

        [TestCase("Music", true)]
        [TestCase("Mis fotos 2024", true)]
        [TestCase("C:evil.dll", false)]
        [TestCase("..", false)]
        [TestCase(".", false)]
        [TestCase("a/b", false)]
        [TestCase("a\\b", false)]
        public void LocalNamesAreOneName(string name, bool ok) =>
            Assert.That(LocalFilesController.IsPlainName(name), Is.EqualTo(ok));

        [TestCase("../../etc/passwd")]
        [TestCase("/../etc/passwd")]
        [TestCase("C:\\Windows\\win.ini")]
        [TestCase("Videos/../../outside.mp4")]
        public void LocalVideoOnlyServesTheLocalFolder(string path) =>
            Assert.That(LocalVideoStreamController.ResolveLocal(path), Is.Null);

        [Test]
        public void LocalVideoResolvesPathsInsideTheLocalFolder()
        {
            var expected = Path.GetFullPath(Path.Combine(FileService.LOCALDIR, "Videos", "clip.mp4"));
            Assert.That(LocalVideoStreamController.ResolveLocal("Videos/clip.mp4"), Is.EqualTo(expected));
            // A leading slash is the root of the local folder, not of the disk
            Assert.That(LocalVideoStreamController.ResolveLocal("/Videos/clip.mp4"), Is.EqualTo(expected));
        }

        // --- headers --------------------------------------------------------------------

        [TestCase("/api/v1/channels/1/files/2/content", "text/html; charset=utf-8", true)]
        [TestCase("/local/page.html", "text/html", true)]
        [TestCase("/api/file/ViewFile/a.svg", "image/svg+xml", true)]
        [TestCase("/webdav/1/", "text/html", true)]
        [TestCase("/app/", "text/html", false)]
        [TestCase("/app/library", "text/html; charset=utf-8", false)]
        [TestCase("/api-docs/index.html", "text/html", false)]
        [TestCase("/local/song.mp3", "audio/mpeg", false)]
        [TestCase("/api/v1/channels", "application/json", false)]
        public void HtmlAndSvgFilesOpenInASandbox(string path, string type, bool sandbox)
        {
            var headers = new HeaderDictionary();
            SecurityHeadersMiddleware.Apply(new PathString(path), type, headers);
            Assert.Multiple(() =>
            {
                Assert.That(headers.ContainsKey("Content-Security-Policy"), Is.EqualTo(sandbox));
                Assert.That(headers["X-Content-Type-Options"].ToString(), Is.EqualTo("nosniff"));
                Assert.That(headers["X-Frame-Options"].ToString(), Is.EqualTo("SAMEORIGIN"));
            });
            if (sandbox) Assert.That(headers["Content-Security-Policy"].ToString(), Is.EqualTo("sandbox"));
        }

        /// <summary>A response feature that runs the OnStarting callbacks when asked to.</summary>
        private sealed class StartableResponse : Microsoft.AspNetCore.Http.Features.HttpResponseFeature
        {
            private readonly List<(Func<object, Task> Callback, object State)> _starting = new();
            public override void OnStarting(Func<object, Task> callback, object state) => _starting.Add((callback, state));
            public async Task StartAsync()
            {
                foreach (var (callback, state) in Enumerable.Reverse(_starting)) await callback(state);
            }
        }

        [TestCase("/app/")]
        [TestCase("/app/library/movies")]
        public async Task TheWebAppIsNotSandboxedWhenTheFallbackRewritesItsPath(string path)
        {
            var response = new StartableResponse();
            var ctx = new DefaultHttpContext();
            ctx.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>(response);
            ctx.Request.Path = path;
            var middleware = new SecurityHeadersMiddleware(c =>
            {
                // What MapFallbackToFile does before the static file is sent
                c.Request.Path = "/index.html";
                c.Response.ContentType = "text/html";
                return Task.CompletedTask;
            });

            await middleware.InvokeAsync(ctx);
            await response.StartAsync();

            Assert.That(ctx.Response.Headers.ContainsKey("Content-Security-Policy"), Is.False);
            Assert.That(ctx.Response.Headers["X-Content-Type-Options"].ToString(), Is.EqualTo("nosniff"));
        }
    }
}

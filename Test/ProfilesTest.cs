using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Controllers.Api.V1;
using TelegramDownloader.Data.db;
using TelegramDownloader.Middleware;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services.WebAuth;

namespace Test
{
    /// <summary>Profiles of the administrator: who may switch to them, their PIN, and what they reach.</summary>
    public class ProfilesTest
    {
        private const string Password = "contraseña-web";

        private static WebUserService NewUsers() =>
            new(DispatchProxy.Create<IDbService, WebAuthServiceTest.FakeDb>(), NullLogger<WebUserService>.Instance);

        // --- the profiles themselves -----------------------------------------------

        [Test]
        public async Task AProfileHasNoPasswordAndNobodySignsInWithIt()
        {
            var users = NewUsers();
            var (leo, error) = await users.CreateProfileAsync("Leo", null);
            Assert.That(error, Is.Null);
            Assert.Multiple(async () =>
            {
                Assert.That(leo!.IsProfile, Is.True);
                Assert.That(leo.PasswordHash, Is.Null);
                Assert.That(users.VerifyLogin("Leo", null), Is.Null);
                Assert.That(users.VerifyLogin("Leo", ""), Is.Null);
                Assert.That(await users.SetPasswordAsync(leo.Id, "una-contraseña"), Does.Contain("no password"));
                Assert.That((await users.CreateProfileAsync("leo", null)).Error, Does.Contain("already exists"));
                Assert.That((await users.CreateAsync("Leo", "una-contraseña")).Error, Does.Contain("already exists"), "users and profiles share names");
                Assert.That(users.Profiles.Select(p => p.Name), Is.EqualTo(new[] { "Leo" }));
            });
        }

        [Test]
        public async Task APinHasFourToEightDigitsAndCanBeRemoved()
        {
            var users = NewUsers();
            Assert.Multiple(async () =>
            {
                Assert.That((await users.CreateProfileAsync("Leo", "123")).Error, Does.Contain("digits"));
                Assert.That((await users.CreateProfileAsync("Leo", "123456789")).Error, Does.Contain("digits"));
                Assert.That((await users.CreateProfileAsync("Leo", "12a4")).Error, Does.Contain("digits"));
            });
            var (leo, _) = await users.CreateProfileAsync("Leo", "1234");
            Assert.That(users.Get(leo!.Id)!.PinHash, Is.Not.EqualTo("1234"), "only a hash is kept");
            Assert.Multiple(() =>
            {
                Assert.That(users.VerifyPin(leo.Id, "1234"), Is.True);
                Assert.That(users.VerifyPin(leo.Id, "4321"), Is.False);
                Assert.That(users.VerifyPin(leo.Id, null), Is.False);
            });

            Assert.That(await users.SetPinAsync(leo.Id, null), Is.Null);
            Assert.That(users.VerifyPin(leo.Id, null), Is.True, "without a PIN it opens");
            Assert.That(users.VerifyPin("unknown", null), Is.False);
        }

        [Test]
        public async Task TheAdministratorMayHaveAPinToo()
        {
            var users = NewUsers();
            Assert.That(users.VerifyPin(WebUser.AdminId, null), Is.True, "no PIN yet");
            Assert.That(await users.SetPinAsync(WebUser.AdminId, "9876"), Is.Null);
            Assert.That(users.VerifyPin(WebUser.AdminId, null), Is.False);
            Assert.That(users.VerifyPin(WebUser.AdminId, "9876"), Is.True);
            Assert.That(users.Users, Is.Empty, "the administrator is still not listed");

            var (ana, _) = await users.CreateAsync("Ana", "contraseña-ana");
            Assert.That(await users.SetPinAsync(ana!.Id, "1234"), Does.Contain("Only the administrator"));
        }

        // --- what a request reaches -------------------------------------------------

        [Test]
        public async Task AnAppOfTheAdministratorUsingAProfileReachesOnlyWhatTheProfileMay()
        {
            var users = NewUsers();
            var (leo, _) = await users.CreateProfileAsync("Leo", null);
            var (device, token) = await users.AddDeviceAsync(WebUser.AdminId, "TV");
            await users.SetDeviceProfileAsync(device.Id, leo!.Id);

            var (status, statusNext) = await WebUserTest.Run(users, "/api/v1/web-auth/status", token);
            Assert.That(statusNext, Is.True);
            Assert.That(status.GetCurrentUser().Id, Is.EqualTo(leo.Id));
            Assert.That(status.GetCurrentUser().IsProfile, Is.True);

            var (config, configNext) = await WebUserTest.Run(users, "/api/v1/config", token);
            Assert.That(configNext, Is.False);
            Assert.That(config.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

            await users.SetDeviceProfileAsync(device.Id, null);
            var (back, backNext) = await WebUserTest.Run(users, "/api/v1/config", token);
            Assert.That(backNext, Is.True);
            Assert.That(back.GetCurrentUser().IsAdmin, Is.True);
        }

        [Test]
        public async Task DeletingAProfileNeverLeavesItsAppsAsTheAdministrator()
        {
            var users = NewUsers();
            var (leo, _) = await users.CreateProfileAsync("Leo", null);
            var (device, token) = await users.AddDeviceAsync(WebUser.AdminId, "TV");
            await users.SetDeviceProfileAsync(device.Id, leo!.Id);

            await users.DeleteAsync(leo.Id);
            Assert.That(users.Get(WebUser.AdminId)!.Devices.Single().ProfileId, Is.EqualTo(WebUserDevice.ChooseProfile));
            var (ctx, next) = await WebUserTest.Run(users, "/api/v1/config", token);
            Assert.That(next, Is.False);
            Assert.That(ctx.GetCurrentUser(), Is.SameAs(CurrentUser.Nobody));
            var (status, statusNext) = await WebUserTest.Run(users, "/api/v1/web-auth/profiles", token);
            Assert.That(statusNext, Is.True, "it can still choose another profile");
        }

        [Test]
        public async Task ABrowserSessionCarriesTheProfileItUses()
        {
            var users = NewUsers();
            var (leo, _) = await users.CreateProfileAsync("Leo", null);
            var ctx = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(WebAuthSession.StampClaim, "stamp"),
                    new Claim(WebAuthSession.ProfileClaim, leo!.Id)
                }, WebAuthSession.Scheme))
            };
            var decision = WebAccessDecision.Allow(AccessMethod.Cookie, WebPathKind.Api);
            Assert.That(WebAccessMiddleware.ResolveUser(ctx, decision, new WebAccessRequest(), users).Id, Is.EqualTo(leo.Id));

            await users.UpdateAsync(leo.Id, null, disabled: true);
            Assert.That(WebAccessMiddleware.ResolveUser(ctx, decision, new WebAccessRequest(), users), Is.SameAs(CurrentUser.Nobody));
        }

        // --- switching ----------------------------------------------------------------

        private WebAuthService _auth = null!;
        private WebUserService _users = null!;
        private ServiceProvider _services = null!;
        private string _mirror = null!;

        [SetUp]
        public async Task SetUp()
        {
            _mirror = Path.Combine(Path.GetTempPath(), $"tfm-profiles-{Guid.NewGuid():N}.json");
            _auth = new WebAuthService(DispatchProxy.Create<IDbService, WebAuthServiceTest.FakeDb>(), NullLogger<WebAuthService>.Instance, _mirror);
            await _auth.LoadAsync(true);
            await _auth.SetupAsync(Password);
            _users = NewUsers();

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
            _services.Dispose();
            if (File.Exists(_mirror)) File.Delete(_mirror);
        }

        /// <summary>A browser signed in as the administrator, using <paramref name="profileId"/>.</summary>
        private WebAuthController Browser(string? profileId = null)
        {
            var ctx = new DefaultHttpContext { RequestServices = _services };
            ctx.Request.Scheme = "https";
            ctx.Request.Host = new HostString("tfm.example.com");
            ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.7");
            ctx.Items[WebAccessMiddleware.DecisionItemKey] = WebAccessDecision.Allow(AccessMethod.Cookie, WebPathKind.WebAuth);
            ctx.Items[WebAccessMiddleware.RequestItemKey] = new WebAccessRequest { Path = "/api/v1/web-auth/profile", PasswordSet = true };
            var claims = new List<Claim>
            {
                new(ClaimTypes.Name, "web"),
                new(WebAuthSession.StampClaim, _auth.SecurityStamp),
                new(WebAuthSession.ModeClaim, "password")
            };
            if (profileId != null) claims.Add(new Claim(WebAuthSession.ProfileClaim, profileId));
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity(claims, WebAuthSession.Scheme));
            ctx.Items[CurrentUserHttpContextExtensions.ItemKey] = WebAccessMiddleware.ProfileOrAdmin(profileId, _users);
            return new WebAuthController(_auth, new PasskeyService(_auth, NullLogger<PasskeyService>.Instance), _users, NullLogger<WebAuthController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = ctx }
            };
        }

        private static int Status(IActionResult r) => r is ObjectResult o ? o.StatusCode ?? 200 : throw new InvalidOperationException(r.GetType().Name);
        private static string? Code(IActionResult r) => r is ObjectResult { Value: ApiResult res } ? res.Error?.Code : null;
        private static T Data<T>(IActionResult r) => ((ApiResult<T>)((ObjectResult)r).Value!).Data!;

        [Test]
        public async Task TheAdministratorSeesItsProfilesAndItsStatusSaysSo()
        {
            var (leo, _) = await _users.CreateProfileAsync("Leo", "1234");
            await _users.CreateProfileAsync("Ana", null);

            var list = Data<WebAuthProfilesDto>(Browser().Profiles());
            Assert.That(list.Profiles.Select(p => p.Name), Is.EqualTo(new[] { WebUser.AdminName, "Ana", "Leo" }));
            Assert.That(list.Profiles.Single(p => p.Name == "Leo").HasPin, Is.True);
            Assert.That(list.ActiveId, Is.EqualTo(WebUser.AdminId));

            var status = Data<WebAuthStatusDto>(await Browser(leo!.Id).Status());
            Assert.That(status.HasProfiles, Is.True);
            Assert.That(status.ProfileId, Is.EqualTo(leo.Id));
            Assert.That(status.User!.IsProfile, Is.True);
            Assert.That(status.User.IsAdmin, Is.False);
            Assert.That(Data<WebAuthProfilesDto>(Browser(leo.Id).Profiles()).ActiveId, Is.EqualTo(leo.Id), "a profile may switch too");
        }

        [Test]
        public async Task SwitchingAsksForThePinOfTheProfileChosen()
        {
            var (leo, _) = await _users.CreateProfileAsync("Leo", "1234");
            await _users.SetPinAsync(WebUser.AdminId, "9876");

            var wrong = await Browser().SelectProfile(new WebAuthSelectProfileRequest { ProfileId = leo!.Id, Pin = "0000" });
            Assert.That(Status(wrong), Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(Code(wrong), Is.EqualTo(ApiErrorCodes.InvalidPin));

            var right = await Browser().SelectProfile(new WebAuthSelectProfileRequest { ProfileId = leo.Id, Pin = "1234" });
            Assert.That(Status(right), Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(Data<WebAuthStatusDto>(right).ProfileId, Is.EqualTo(leo.Id));
            Assert.That(Data<WebAuthStatusDto>(right).User!.Name, Is.EqualTo("Leo"));

            // Back to the administrator: only with its PIN.
            Assert.That(Code(await Browser(leo.Id).SelectProfile(new WebAuthSelectProfileRequest { ProfileId = WebUser.AdminId })), Is.EqualTo(ApiErrorCodes.InvalidPin));
            var admin = await Browser(leo.Id).SelectProfile(new WebAuthSelectProfileRequest { ProfileId = WebUser.AdminId, Pin = "9876" });
            Assert.That(Data<WebAuthStatusDto>(admin).User!.IsAdmin, Is.True);
        }

        [Test]
        public async Task TooManyWrongPinsLockTheProfileForAWhile()
        {
            var (leo, _) = await _users.CreateProfileAsync("Leo", "1234");
            for (var i = 0; i <= LoginRateLimiter.MaxFailures; i++)
                await Browser().SelectProfile(new WebAuthSelectProfileRequest { ProfileId = leo!.Id, Pin = "0000" });
            var locked = await Browser().SelectProfile(new WebAuthSelectProfileRequest { ProfileId = leo!.Id, Pin = "1234" });
            Assert.That(Status(locked), Is.EqualTo(StatusCodes.Status429TooManyRequests));
        }

        [Test]
        public async Task AProfileThatDoesNotExistCannotBeChosen()
        {
            var (ana, _) = await _users.CreateAsync("Ana", "contraseña-ana");
            Assert.That(Status(await Browser().SelectProfile(new WebAuthSelectProfileRequest { ProfileId = "nope" })), Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(Status(await Browser().SelectProfile(new WebAuthSelectProfileRequest { ProfileId = ana!.Id })), Is.EqualTo(StatusCodes.Status404NotFound), "a user is not a profile");
        }
    }
}

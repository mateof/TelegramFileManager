using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Data.db;
using TelegramDownloader.Middleware;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;
using TelegramDownloader.Services.WebAuth;
using Test.Library;

namespace Test
{
    /// <summary>The users: their accounts, the keys of their apps, what they reach and their own progress.</summary>
    public class WebUserTest
    {
        private static WebUserService NewUsers() =>
            new(DispatchProxy.Create<IDbService, WebAuthServiceTest.FakeDb>(), NullLogger<WebUserService>.Instance);

        [Test]
        public async Task UsersHaveUniqueNamesAndTheirOwnPassword()
        {
            var users = NewUsers();
            var (ana, error) = await users.CreateAsync("Ana", "contraseña-ana");
            Assert.That(error, Is.Null);
            Assert.Multiple(async () =>
            {
                Assert.That((await users.CreateAsync("ana", "otra-contraseña")).Error, Does.Contain("already exists"));
                Assert.That((await users.CreateAsync("Admin", "otra-contraseña")).Error, Does.Contain("reserved"));
                Assert.That((await users.CreateAsync("Luis", "corta")).Error, Does.Contain("at least"));
                Assert.That(users.VerifyLogin("ANA", "contraseña-ana")?.Id, Is.EqualTo(ana!.Id));
                Assert.That(users.VerifyLogin("Ana", "mala-contraseña"), Is.Null);
            });

            await users.UpdateAsync(ana!.Id, null, disabled: true);
            Assert.That(users.VerifyLogin("Ana", "contraseña-ana"), Is.Null, "a disabled user cannot sign in");
        }

        [Test]
        public async Task AppKeysWorkUntilRevokedOrTheUserIsDisabled()
        {
            var users = NewUsers();
            var (ana, _) = await users.CreateAsync("Ana", "contraseña-ana");
            var (device, token) = await users.AddDeviceAsync(ana!.Id, "Fire TV");

            Assert.That(token, Does.StartWith(WebUserService.TokenPrefix));
            Assert.That(users.Get(ana.Id)!.Devices.Single().TokenHash, Is.Not.EqualTo(token), "only a hash is kept");
            Assert.That(users.FindByToken(token)?.User.Id, Is.EqualTo(ana.Id));
            Assert.That(users.FindByToken(token + "x"), Is.Null);

            await users.UpdateAsync(ana.Id, null, disabled: true);
            Assert.That(users.FindByToken(token), Is.Null, "disabled");
            await users.UpdateAsync(ana.Id, null, disabled: false);
            Assert.That(users.FindByToken(token), Is.Not.Null);

            await users.RemoveDeviceAsync(ana.Id, device.Id);
            Assert.That(users.FindByToken(token), Is.Null, "revoked");
        }

        [Test]
        public async Task TheAdministratorCanSignAppsInToo()
        {
            var users = NewUsers();
            var (_, token) = await users.AddDeviceAsync(WebUser.AdminId, "Móvil");
            Assert.That(users.FindByToken(token)?.User.IsAdmin, Is.True);
            Assert.That(users.Users, Is.Empty, "the administrator is not listed");
        }

        [Test]
        public async Task DeletingAUserEndsItsKeys()
        {
            var users = NewUsers();
            var (ana, _) = await users.CreateAsync("Ana", "contraseña-ana");
            var (_, token) = await users.AddDeviceAsync(ana!.Id, "Móvil");
            Assert.That(await users.DeleteAsync(ana.Id), Is.True);
            Assert.That(users.FindByToken(token), Is.Null);
            Assert.That(await users.DeleteAsync(WebUser.AdminId), Is.False);
        }

        // --- what a request reaches ------------------------------------------------

        private sealed class PasswordAuth : IWebAuthService
        {
            public bool PasswordSet => true;
            public bool LanBypassEnabled => false;
            public string SecurityStamp => "stamp";
            public LoginRateLimiter RateLimiter { get; } = new();
            public event Action? Changed { add { } remove { } }
            public Task LoadAsync(bool databaseAvailable) => Task.CompletedTask;
            public bool VerifyPassword(string? password) => false;
            public Task<WebAuthResult> SetupAsync(string? password) => throw new NotSupportedException();
            public Task<WebAuthResult> ChangePasswordAsync(string? c, string? n) => throw new NotSupportedException();
            public Task<WebAuthResult> RemovePasswordAsync(string? c) => throw new NotSupportedException();
            public Task SetLanBypassAsync(bool enabled) => throw new NotSupportedException();
            public IReadOnlyList<WebPasskey> Passkeys => Array.Empty<WebPasskey>();
            public string? PasskeyUserHandle => null;
            public string? PasskeyRpId => null;
            public IReadOnlyList<string> PasskeyOrigins => Array.Empty<string>();
            public Task<bool> UpdatePasskeysAsync(Func<WebAuthSettings, bool> change) => throw new NotSupportedException();
        }

        private static async Task<(HttpContext Ctx, bool NextCalled)> Run(WebUserService users, string path, string? key)
        {
            var ctx = new DefaultHttpContext();
            ctx.Request.Method = "GET";
            ctx.Request.Scheme = "https";
            ctx.Request.Host = new HostString("tfm.example.com");
            ctx.Request.Path = path;
            ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.9");
            ctx.Response.Body = new MemoryStream();
            if (key != null) ctx.Request.Headers[WebAccessMiddleware.ApiKeyHeader] = key;

            var next = false;
            await new ConnectionInfoCaptureMiddleware(_ => Task.CompletedTask).InvokeAsync(ctx);
            var mw = new WebAccessMiddleware(_ => { next = true; return Task.CompletedTask; }, NullLogger<WebAccessMiddleware>.Instance);
            await mw.InvokeAsync(ctx, new PasswordAuth(), users);
            return (ctx, next);
        }

        [Test]
        public async Task AUserWithoutPermissionsReachesOnlyItsSession()
        {
            var users = NewUsers();
            var (ana, _) = await users.CreateAsync("Ana", "contraseña-ana");
            var (_, token) = await users.AddDeviceAsync(ana!.Id, "Móvil");

            var (status, statusNext) = await Run(users, "/api/v1/web-auth/status", token);
            Assert.That(statusNext, Is.True);
            Assert.That(status.GetCurrentUser().Id, Is.EqualTo(ana.Id));

            foreach (var path in new[] { "/api/v1/channels", "/api/v1/library/items", "/api/v1/config", "/api/v1/users", "/hubs/events", "/api/mobile/channels", "/api/file/x" })
            {
                var (ctx, next) = await Run(users, path, token);
                Assert.That(next, Is.False, path);
                Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden), path);
            }
        }

        [Test]
        public async Task AnAdministratorAppKeyReachesEverything()
        {
            var users = NewUsers();
            var (_, token) = await users.AddDeviceAsync(WebUser.AdminId, "Móvil");
            var (ctx, next) = await Run(users, "/api/v1/config", token);
            Assert.That(next, Is.True);
            Assert.That(ctx.GetCurrentUser().IsAdmin, Is.True);
        }

        [Test]
        public async Task ARevokedKeyIsReportedAsWrong()
        {
            var users = NewUsers();
            var (ana, _) = await users.CreateAsync("Ana", "contraseña-ana");
            var (device, token) = await users.AddDeviceAsync(ana!.Id, "Móvil");
            await users.RemoveDeviceAsync(ana.Id, device.Id);

            var (ctx, next) = await Run(users, "/api/v1/web-auth/status", token);
            Assert.That(next, Is.True, "the web-auth endpoints stay reachable");
            Assert.That(ctx.GetCurrentUser(), Is.SameAs(CurrentUser.Nobody), "never the administrator");

            (ctx, next) = await Run(users, "/api/v1/channels", token);
            Assert.That(next, Is.False);
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
        }

        // --- profiles ------------------------------------------------------------

        [Test]
        public async Task EachUserHasItsOwnProgress()
        {
            var db = new FakeLibraryDb();
            db.Files[LibraryFile.KeyOf(1, "a")] = new LibraryFile { ChannelId = 1, FileId = "a", FileName = "Dune.mkv", ItemId = "dune" };
            var source = new FakeProviderSource();
            var scan = new LibraryScanService(db, source, NullLogger<LibraryScanService>.Instance);
            LibraryService As(string profile) => new(db, scan, source, null!, NullLogger<LibraryService>.Instance, new FixedLibraryProfile(profile));

            await As(WebUser.AdminId).SetWatchedAsync(1, "a", true);
            await As("ana").UpdateWatchAsync(1, "a", new TelegramDownloader.Models.Api.LibraryWatchUpdateRequest { PositionMs = 60_000, DurationMs = 600_000 });

            var admin = await db.GetWatch(WebUser.AdminId, 1, "a");
            var ana = await db.GetWatch("ana", 1, "a");
            Assert.Multiple(() =>
            {
                Assert.That(admin!.Id, Is.EqualTo("1:a"), "the administrator keeps the ids of before");
                Assert.That(admin.Completed, Is.True);
                Assert.That(ana!.Id, Is.EqualTo("ana/1:a"));
                Assert.That(ana.Profile, Is.EqualTo("ana"));
                Assert.That(ana.Completed, Is.False);
                Assert.That(ana.PositionMs, Is.EqualTo(60_000));
            });

            Assert.That((await db.GetWatchInProgress("ana")).Select(w => w.Id), Is.EqualTo(new[] { "ana/1:a" }));
            Assert.That(await db.GetWatchInProgress(WebUser.AdminId), Is.Empty);

            // A file linked to another item takes everybody's progress with it.
            db.Files[LibraryFile.KeyOf(1, "a")].ItemId = "dune-2021";
            await scan.LinkWatchAsync(db.Files[LibraryFile.KeyOf(1, "a")]);
            Assert.That((await db.GetWatchOfFilesAllProfiles(new[] { "1:a" })).Select(w => w.ItemId), Is.All.EqualTo("dune-2021"));

            await db.DeleteWatchProfile("ana");
            Assert.That(await db.GetWatch("ana", 1, "a"), Is.Null);
            Assert.That(await db.GetWatch(WebUser.AdminId, 1, "a"), Is.Not.Null);
        }
    }
}

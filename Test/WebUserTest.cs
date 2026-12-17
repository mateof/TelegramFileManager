using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Data.db;
using TelegramDownloader.Middleware;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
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

        internal sealed class PasswordAuth : IWebAuthService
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

        internal static async Task<(HttpContext Ctx, bool NextCalled)> Run(WebUserService users, string path, string? key, string method = "GET", FakeLibraryDb? library = null)
        {
            var ctx = new DefaultHttpContext();
            ctx.Request.Method = method;
            ctx.Request.Scheme = "https";
            ctx.Request.Host = new HostString("tfm.example.com");
            ctx.Request.Path = path;
            ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.9");
            ctx.Response.Body = new MemoryStream();
            if (key != null) ctx.Request.Headers[WebAccessMiddleware.ApiKeyHeader] = key;

            var next = false;
            await new ConnectionInfoCaptureMiddleware(_ => Task.CompletedTask).InvokeAsync(ctx);
            var mw = new WebAccessMiddleware(_ => { next = true; return Task.CompletedTask; }, NullLogger<WebAccessMiddleware>.Instance);
            await mw.InvokeAsync(ctx, new PasswordAuth(), users, new UserAccess(library ?? new FakeLibraryDb()));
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

        // --- permissions -----------------------------------------------------------

        private static LibraryItem Rated(FakeLibraryDb db, string id, string? esRating, long channelId, string fileId)
        {
            var item = new LibraryItem { Id = id, Title = id, Kind = LibraryKind.Movie };
            if (esRating != null) item.Certifications["ES"] = esRating;
            db.Items[id] = item;
            db.Files[LibraryFile.KeyOf(channelId, fileId)] = new LibraryFile { ChannelId = channelId, FileId = fileId, FileName = id + ".mkv", ItemId = id, Status = LibraryFileStatus.Matched };
            return item;
        }

        private static async Task<(WebUserService Users, string Token)> UserWith(WebUserPermissions permissions)
        {
            var users = NewUsers();
            var (ana, _) = await users.CreateAsync("Ana", "contraseña-ana");
            await users.SetPermissionsAsync(ana!.Id, permissions);
            var (_, token) = await users.AddDeviceAsync(ana.Id, "Fire TV");
            return (users, token);
        }

        [TestCase("ES", "12", 12)]
        [TestCase("ES", "A", 0)]
        [TestCase("ES", "18", 18)]
        [TestCase("US", "PG-13", 13)]
        [TestCase("US", "TV-MA", 17)]
        [TestCase("GB", "12A", 12)]
        [TestCase("DE", "FSK 16", 16)]
        [TestCase("US", "NR", null)]
        [TestCase("US", "", null)]
        public void AgeOfARating(string country, string rating, int? age)
        {
            Assert.That(LibraryAgeRating.AgeOf(country, rating), Is.EqualTo(age));
        }

        [Test]
        public void AgeOfATitle()
        {
            var item = new LibraryItem { Certifications = { ["US"] = "R", ["FR"] = "12" } };
            Assert.That(LibraryAgeRating.AgeOf(item), Is.EqualTo(17), "the US one when the library country has none");
            item.Certifications["US"] = "NR";
            Assert.That(LibraryAgeRating.AgeOf(item), Is.EqualTo(12), "else the highest known");
            item.AgeOverride = 7;
            Assert.That(LibraryAgeRating.AgeOf(item), Is.EqualTo(7), "the one set by hand wins");
            Assert.That(LibraryAgeRating.Allows(null, new LibraryItem()), Is.True, "no limit");
            Assert.That(LibraryAgeRating.Allows(12, new LibraryItem()), Is.False, "unknown age with a limit: hidden");
        }

        [Test]
        public async Task TheLibrarySectionOpensTheCatalogueAndItsFilesWithinTheAge()
        {
            var db = new FakeLibraryDb();
            Rated(db, "kids", "7", 5, "f7");
            Rated(db, "adults", "16", 5, "f16");
            Rated(db, "unknown", null, 5, "fx");
            var (users, token) = await UserWith(new WebUserPermissions { Sections = { UserSections.Library }, MaxAge = 12 });

            async Task<bool> Can(string path, string method = "GET") => (await Run(users, path, token, method, db)).NextCalled;
            Assert.Multiple(async () =>
            {
                Assert.That(await Can("/api/v1/library/items"), Is.True);
                Assert.That(await Can("/api/v1/library/items/kids"), Is.True);
                Assert.That(await Can("/api/v1/library/images/abc"), Is.True);
                Assert.That(await Can("/api/v1/library/watch/5/f7", "PUT"), Is.True, "its own progress");
                Assert.That(await Can("/api/v1/library/items/kids/watched", "POST"), Is.True);
                Assert.That(await Can("/api/v1/channels/5/files/f7/content"), Is.True, "a title it may see, in a channel it was not given");
                Assert.That(await Can("/api/v1/channels/5/files/f7/transcoded"), Is.True);
                Assert.That(await Can("/api/v1/channels/5/files/f16/content"), Is.False, "above its age");
                Assert.That(await Can("/api/v1/channels/5/files/fx/content"), Is.False, "age unknown");
                Assert.That(await Can("/api/v1/channels/5/files/other/content"), Is.False, "not in the library");
                Assert.That(await Can("/api/v1/channels/5/files"), Is.False, "the channel itself stays closed");
                Assert.That(await Can("/api/v1/library/lists"), Is.True, "its own lists");
                Assert.That(await Can("/api/v1/library/lists", "POST"), Is.True);
                Assert.That(await Can("/api/v1/library/lists/watchlist/items/kids", "PUT"), Is.True);
                Assert.That(await Can("/api/v1/library/lists/abc", "PATCH"), Is.True);
                Assert.That(await Can("/api/v1/library/lists/order", "PUT"), Is.True);
                Assert.That(await Can("/api/v1/library/scan", "POST"), Is.False);
                Assert.That(await Can("/api/v1/library/stats"), Is.True, "reduced to what it sees");
                Assert.That(await Can("/api/v1/library/files"), Is.False);
                Assert.That(await Can("/api/v1/library/items/kids/identify", "PUT"), Is.False);
                Assert.That(await Can("/api/v1/library/items/kids/age", "PUT"), Is.False);
                Assert.That(await Can("/api/v1/channels"), Is.False, "no channels given");
                Assert.That(await Can("/api/v1/config"), Is.False);
                Assert.That(await Can("/api/mobile/capabilities"), Is.True);
            });
        }

        [Test]
        public async Task GivenChannelsCanOnlyBeRead()
        {
            var (users, token) = await UserWith(new WebUserPermissions { Channels = { 9 } });
            async Task<bool> Can(string path, string method = "GET") => (await Run(users, path, token, method)).NextCalled;
            Assert.Multiple(async () =>
            {
                Assert.That(await Can("/api/v1/channels"), Is.True);
                Assert.That(await Can("/api/v1/channels/9"), Is.True);
                Assert.That(await Can("/api/v1/channels/9/files"), Is.True);
                Assert.That(await Can("/api/v1/channels/9/files/abc/content"), Is.True);
                Assert.That(await Can("/api/v1/channels/9/messages"), Is.True);
                Assert.That(await Can("/api/v1/channels/9/messages/12/thumbnail"), Is.True);
                Assert.That(await Can("/api/v1/channels/9/topics"), Is.True, "the topics of a group it was given");
                Assert.That(await Can("/api/v1/channels/8/topics"), Is.False, "the topics of another group");
                Assert.That(await Can("/api/v1/channels/9/refresh"), Is.False, "a GET that changes things");
                Assert.That(await Can("/api/v1/channels/9/files/export"), Is.True, "files/{id} shape, answered by the files controller");
                Assert.That(await Can("/api/v1/channels/9/files", "POST"), Is.False);
                Assert.That(await Can("/api/v1/channels/9/files/abc", "DELETE"), Is.False);
                Assert.That(await Can("/api/v1/channels/8/files"), Is.False, "another channel");
                Assert.That(await Can("/api/v1/channels/favorites"), Is.False);
                Assert.That(await Can("/api/v1/library/items"), Is.False, "no library section");
            });
        }

        [Test]
        public async Task AllChannelsOpensEveryChannelButTheHiddenOnes()
        {
            var config = GeneralConfigStatic.config ??= new GeneralConfig();
            var before = config.HiddenChannels;
            config.HiddenChannels = new List<long> { 7 };
            try
            {
                var (users, token) = await UserWith(new WebUserPermissions { AllChannels = true });
                async Task<bool> Can(string path, string method = "GET") => (await Run(users, path, token, method)).NextCalled;
                Assert.Multiple(async () =>
                {
                    Assert.That(await Can("/api/v1/channels"), Is.True);
                    Assert.That(await Can("/api/v1/channels/9/files"), Is.True);
                    Assert.That(await Can("/api/v1/channels/123/files/abc/content"), Is.True, "also channels added later");
                    Assert.That(await Can("/api/v1/channels/9/files", "POST"), Is.False, "still read-only");
                    Assert.That(await Can("/api/v1/channels/7/files"), Is.False, "a hidden channel");
                    Assert.That(await Can("/api/v1/library/items"), Is.False, "no library section");
                });

                // A hidden channel given by name is open.
                var given = CurrentUser.From(new WebUser { Name = "eva", Permissions = { AllChannels = true, Channels = { 7 } } });
                Assert.That(given.MayBrowseChannel(7), Is.True);
                Assert.That(given.HasChannels, Is.True);
                Assert.That(CurrentUser.From(new WebUser { Name = "ana" }).HasChannels, Is.False);
                Assert.That(ApiUserPermissionsDto.From(given.Permissions).AllChannels, Is.True);
            }
            finally
            {
                config.HiddenChannels = before;
            }
        }

        [Test]
        public async Task TheCatalogueOfAUserStopsAtItsAge()
        {
            var db = new FakeLibraryDb();
            Rated(db, "kids", "7", 5, "f7");
            Rated(db, "adults", "16", 5, "f16");
            Rated(db, "unknown", null, 5, "fx");
            var source = new FakeProviderSource();
            var scan = new LibraryScanService(db, source, NullLogger<LibraryScanService>.Instance);
            LibraryService As(string profile, int? maxAge = null) => new(db, scan, source, null!, NullLogger<LibraryService>.Instance, new FixedLibraryProfile(profile, maxAge));

            var ana = As("ana", 12);
            Assert.That((await ana.ListItemsAsync(new LibraryItemsFilter(), null, false, "http://x")).Select(i => i.Id), Is.EqualTo(new[] { "kids" }));
            Assert.That(await ana.GetItemDetailAsync("adults", "http://x"), Is.Null);
            Assert.That(await ana.CanSeeFileAsync(5, "f7"), Is.True);
            Assert.That(await ana.CanSeeFileAsync(5, "f16"), Is.False);
            Assert.That((await As("luis").ListItemsAsync(new LibraryItemsFilter(), null, false, "http://x")).Count, Is.EqualTo(3), "a user without a limit sees all");
            Assert.That((await As(WebUser.AdminId).ListItemsAsync(new LibraryItemsFilter(), null, false, "http://x")).Count, Is.EqualTo(3));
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

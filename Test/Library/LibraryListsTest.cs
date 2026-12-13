using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;

namespace Test.Library
{
    /// <summary>"Mi lista", own lists and smart lists: of each user, with what it may see.</summary>
    public class LibraryListsTest
    {
        private const string Url = "http://x";
        private FakeLibraryDb _db = null!;
        private LibraryScanService _scan = null!;
        private FakeProviderSource _source = null!;

        [SetUp]
        public void SetUp()
        {
            _db = new FakeLibraryDb();
            _source = new FakeProviderSource();
            _scan = new LibraryScanService(_db, _source, NullLogger<LibraryScanService>.Instance);
            Title("dune", LibraryKind.Movie, "Ciencia ficción", "12", 1, "f1");
            Title("up", LibraryKind.Movie, "Animación", "A", 1, "f2");
            Title("bear", LibraryKind.Series, "Drama", "16", 1, "f3");
        }

        private void Title(string id, string kind, string genre, string esRating, long channel, string fileId)
        {
            var item = new LibraryItem { Id = id, Title = id, Kind = kind, Genres = { genre }, Certifications = { ["ES"] = esRating } };
            _db.Items[id] = item;
            _db.Files[LibraryFile.KeyOf(channel, fileId)] = new LibraryFile { ChannelId = channel, FileId = fileId, FileName = id + ".mkv", ItemId = id, Status = LibraryFileStatus.Matched, Episode = kind == LibraryKind.Series ? 1 : null, Season = kind == LibraryKind.Series ? 1 : null };
        }

        private LibraryService As(string profile, int? maxAge = null) =>
            new(_db, _scan, _source, null!, NullLogger<LibraryService>.Instance, new FixedLibraryProfile(profile, maxAge));

        [Test]
        public async Task EachUserHasItsOwnWatchlist()
        {
            var admin = As(WebUser.AdminId);
            var ana = As("ana");
            Assert.That(await admin.AddToListAsync("watchlist", "dune"), Is.Null);

            var mine = (await admin.ListsAsync(Url)).Single();
            Assert.Multiple(async () =>
            {
                Assert.That(mine.IsWatchlist, Is.True);
                Assert.That(mine.Count, Is.EqualTo(1));
                Assert.That((await ana.ListsAsync(Url)).Single().Count, Is.Zero, "Ana's is another one");
                Assert.That(await ana.ListAsync(mine.Id, Url), Is.Null, "the administrator's list is not Ana's");
                Assert.That((await ana.ListAsync("watchlist", Url))!.Items, Is.Empty, "\"watchlist\" is always the caller's");
                Assert.That((await admin.GetItemDetailAsync("dune", Url))!.InWatchlist, Is.True);
            });
        }

        [Test]
        public async Task AWatchedMovieLeavesTheWatchlistButASeriesStays()
        {
            var admin = As(WebUser.AdminId);
            await admin.AddToListAsync("watchlist", "dune");
            await admin.AddToListAsync("watchlist", "bear");
            await admin.SetWatchedAsync(1, "f1", true);
            await admin.SetWatchedAsync(1, "f3", true);
            var items = (await admin.ListAsync("watchlist", Url))!.Items!.Select(i => i.Id);
            Assert.That(items, Is.EqualTo(new[] { "bear" }));
        }

        [Test]
        public async Task OwnListsKeepTheirOrderAndCannotTouchOthers()
        {
            var admin = As(WebUser.AdminId);
            var (list, error) = await admin.CreateListAsync(new LibraryListCreateRequest { Name = "Para el finde" });
            Assert.That(error, Is.Null);
            await admin.AddToListAsync(list!.Id, "dune");
            await admin.AddToListAsync(list.Id, "up");
            await admin.AddToListAsync(list.Id, "up");
            await admin.ReorderListAsync(list.Id, new() { "up", "dune" });
            Assert.That((await admin.ListAsync(list.Id, Url))!.Items!.Select(i => i.Id), Is.EqualTo(new[] { "up", "dune" }));

            var ana = As("ana");
            Assert.Multiple(async () =>
            {
                Assert.That(await ana.ListAsync(list.Id, Url), Is.Null);
                Assert.That(await ana.AddToListAsync(list.Id, "bear"), Is.EqualTo("not found"));
                Assert.That(await ana.DeleteListAsync(list.Id), Is.EqualTo("not found"));
                Assert.That(await admin.DeleteListAsync("watchlist"), Does.Contain("cannot"));
                Assert.That((await admin.CreateListAsync(new LibraryListCreateRequest { Name = " " })).Error, Is.Not.Null);
            });
            Assert.That(await admin.DeleteListAsync(list.Id), Is.Null);
        }

        [Test]
        public async Task SmartListsFollowTheirFilter()
        {
            var admin = As(WebUser.AdminId);
            var (list, _) = await admin.CreateListAsync(new LibraryListCreateRequest
            {
                Name = "Pelis sin ver",
                Kind = LibraryListKind.Smart,
                Filter = new LibraryListFilter { Kind = LibraryKind.Movie, Watch = "Unwatched", SortBy = "lastPlayed" }
            });
            Assert.That((await admin.ListAsync(list!.Id, Url))!.Items!.Select(i => i.Id), Is.EquivalentTo(new[] { "dune", "up" }));
            await admin.SetWatchedAsync(1, "f2", true);
            Assert.That((await admin.ListAsync(list.Id, Url))!.Items!.Select(i => i.Id), Is.EqualTo(new[] { "dune" }), "always up to date");
            Assert.That(await admin.AddToListAsync(list.Id, "bear"), Does.Contain("Smart"));
            Assert.That((await admin.CreateListAsync(new LibraryListCreateRequest { Name = "x", Kind = "smart", Filter = new LibraryListFilter { Watch = "nunca" } })).Error, Is.Not.Null);
        }

        [Test]
        public async Task AListOnlyShowsWhatTheUserMaySee()
        {
            var kid = As("kid", maxAge: 12);
            Assert.That(await kid.AddToListAsync("watchlist", "bear"), Is.EqualTo("not found"), "above its age");
            await kid.AddToListAsync("watchlist", "dune");
            Assert.That((await kid.ListAsync("watchlist", Url))!.Items!.Select(i => i.Id), Is.EqualTo(new[] { "dune" }));

            // The administrator raises the age of the title: it goes out of the list of the user
            _db.Items["dune"].AgeOverride = 18;
            Assert.That((await kid.ListAsync("watchlist", Url))!.Items, Is.Empty);

            var (smart, _) = await kid.CreateListAsync(new LibraryListCreateRequest { Name = "Todo", Kind = LibraryListKind.Smart });
            Assert.That((await kid.ListAsync(smart!.Id, Url))!.Items!.Select(i => i.Id), Is.EqualTo(new[] { "up" }));
        }
    }
}
